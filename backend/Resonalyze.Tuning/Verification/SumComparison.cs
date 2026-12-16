using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Verification;

/// <summary>
/// One junction band's comparison between the predicted and the measured sum (Req. 23.1, 23.2): the RMS magnitude difference
/// in dB on the method's own grid, and the Vale each side reads. A band with no usable bin carries no reading at all — it is
/// null rather than a 0 dB error, so a capture measured too quietly never looks like an exact match.
/// </summary>
/// <param name="Junction">The junction id the band belongs to, e.g. "sub-midbass".</param>
/// <param name="RmsErrorDb">
/// The RMS of the per-bin magnitude difference between predicted and measured, in dB, always ≥ 0 (the reading the approval
/// compares with its bar); null when the band cannot be read.
/// </param>
/// <param name="PredictedDipDb">The Vale the predicted sum reads, in dB relative to its fit band; null when none.</param>
/// <param name="MeasuredDipDb">The Vale the measured sum reads, in dB relative to its fit band; null when none.</param>
/// <param name="ArrivalDifferenceMs">
/// The common time shift that best lines the sums up, in ms, positive when the prediction arrives after the measurement; null
/// when it could not be read. Reported per band because a displacement shows up wherever the phases are well posed.
/// </param>
/// <param name="Bins">How many bins entered the error.</param>
public sealed record SumBand(
    string Junction,
    double? RmsErrorDb,
    double? PredictedDipDb,
    double? MeasuredDipDb,
    double? ArrivalDifferenceMs,
    int Bins);

/// <summary>
/// One sum's comparison (Req. 23.1–23.3): which sum it was, at which microphone point, the error and the Vales of each
/// junction band it covers, and the sums' arrival times. The arrival is not decoration: a common time shift between rounds
/// leaves every magnitude bit-identical — the sum simply moves in time — so a magnitude-only comparison cannot see it, and
/// the round hypothesis is read from these two numbers instead (Req. 23.3).
/// </summary>
/// <param name="Kind">The predefined sum, or null for a channel or group named by id.</param>
/// <param name="ChannelOrGroupId">The channel or group the comparison is about; null for a predefined sum.</param>
/// <param name="MemberChannelIds">The channels that played together, in the order they are read.</param>
/// <param name="PointId">The microphone point the measured sum was taken at.</param>
/// <param name="Bands">One entry per junction band the sum covers, in the method's own order.</param>
/// <param name="WorstRmsErrorDb">The worst band's error, in dB; null when no band could be read.</param>
/// <param name="MeasuredArrivalMs">The measured sum's arrival, in ms after the loopback reference; null when it has none.</param>
/// <param name="MeasurementId">The id of the verification-sum capture that was compared.</param>
public sealed record SumComparison(
    SumKind? Kind,
    string? ChannelOrGroupId,
    IReadOnlyList<string> MemberChannelIds,
    string PointId,
    IReadOnlyList<SumBand> Bands,
    double? WorstRmsErrorDb,
    double? MeasuredArrivalMs,
    string MeasurementId)
{
    /// <summary>
    /// A stable key: the sum's own name, or the channel or group id. Two comparisons of the same sum at the same point
    /// carry the same key, so a consumer can index the report without depending on the order of the list.
    /// </summary>
    public string Key => Kind is { } kind ? kind.ToString() : ChannelOrGroupId ?? string.Empty;

    /// <summary>
    /// True when every junction band the sum covers was readable and each stays at 1 dB or under AND none is displaced past
    /// the profile's delay tolerance (Req. 23.2, 25.2). The displacement is part of the verdict because a common time shift
    /// is a real mismatch the magnitude cannot express.
    /// </summary>
    /// <remarks>
    /// A band with no reading is NOT a pass: a <c>System</c> sum whose upper junctions the capture never covered would
    /// otherwise be approved on the single band it could read, reporting a whole-system verification that never happened.
    /// Insufficient coverage is a different answer from a measured failure, and <see cref="UnreadableBands"/> says which.
    /// </remarks>
    public bool MagnitudePassed =>
        Bands.Count > 0 &&
        Bands.All(band => band.RmsErrorDb is not null) &&
        Bands.All(band =>
            (band.RmsErrorDb is not { } error || error <= VerificationTolerances.ApprovalDb) &&
            (band.ArrivalDifferenceMs is not { } shift || Math.Abs(shift) <= VerificationTolerances.ArrivalToleranceMs));

    /// <summary>How many bands carried a reading.</summary>
    public int ReadableBands => Bands.Count(band => band.RmsErrorDb is not null);

    /// <summary>
    /// The junctions this sum covers that the capture could not be read in. Non-empty means the comparison is
    /// incomplete — missing data, not a failure — and <see cref="MagnitudePassed"/> is false.
    /// </summary>
    public IReadOnlyList<string> UnreadableBands => Array.AsReadOnly(
        Bands.Where(band => band.RmsErrorDb is null).Select(band => band.Junction).ToArray());

    /// <summary>True when at least one band was readable and every band was: the comparison covers what it claims.</summary>
    public bool HasFullCoverage => Bands.Count > 0 && ReadableBands == Bands.Count;
}

/// <summary>The numbers the verification decides with, in one place so the service and the tests cannot drift apart.</summary>
public static class VerificationTolerances
{
    /// <summary>
    /// The band a junction is compared over: its crossing window widened to its dip band, which is the region where BOTH ways
    /// carry the sum and a difference between predicted and measured therefore means something. The service and the cause
    /// search read this one definition, so a cause is scored on exactly the band the approval was decided on.
    /// </summary>
    /// <param name="junction">The junction class.</param>
    /// <exception cref="ArgumentNullException"><paramref name="junction"/> is null.</exception>
    public static (double LowHz, double HighHz) BandOf(Junctions.JunctionClass junction)
    {
        ArgumentNullException.ThrowIfNull(junction);
        return (
            Math.Min(junction.DipBand.Lo, junction.CrossingWindow.Lo),
            Math.Max(junction.DipBand.Hi, junction.CrossingWindow.Hi));
    }

    /// <summary>The band error the verification approves at, in dB (Req. 23.2).</summary>
    public const double ApprovalDb = 1.0;

    /// <summary>
    /// How far the prediction and the measurement may arrive apart and still describe the same run, in ms (the profile's
    /// delay tolerance, Req. 13.3). A common time shift above this is the round's own signature (Req. 23.3).
    /// </summary>
    public const double ArrivalToleranceMs = 0.10;

    /// <summary>The fewest bins a band needs to be read at all; below it the band has no level to compare.</summary>
    public const int MinimumBins = 3;
}
