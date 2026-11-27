namespace Resonalyze.Tuning.Junctions;

/// <summary>
/// One junction candidate as the ranking reads it (Req. 13.4–13.9): its delay from the captures, its polarity, and the
/// metrics the ranking orders by. The ranking is a pure function of these fields, so it can be written once for the
/// subwoofer solver and the fine-tune tool alike.
/// </summary>
/// <param name="Key">A stable ordinal key, used only to break an exact tie deterministically.</param>
/// <param name="DelayTicks">The delay the candidate dials, in device ticks. Its magnitude is what the near-tie rule
/// minimizes (Req. 13.5).</param>
/// <param name="Invert">The polarity is inverted; a normal-polarity candidate wins an exact |τ| tie (Req. 13.6).</param>
/// <param name="MarginOct">The candidate's Margin, in octaves (Req. 13.3).</param>
/// <param name="WorstWidthOct">The worst-case Largura_30, in octaves (Req. 13.2, 13.4).</param>
/// <param name="MedianWidthOct">The median Largura_30, in octaves (Req. 13.2, 13.4).</param>
/// <param name="MedianLossDb">The median Perda_de_Soma, in dB (Req. 13.5).</param>
/// <param name="MedianDipDb">The median Vale, in dB (Req. 13.8).</param>
/// <param name="MeetsDipLimit">The dip passed its limit; a candidate that does not is listed only with the flag
/// (Req. 13.8, 13.9).</param>
public sealed record RankedCandidate(
    string Key,
    int DelayTicks,
    bool Invert,
    double MarginOct,
    double WorstWidthOct,
    double MedianWidthOct,
    double MedianLossDb,
    double MedianDipDb,
    bool MeetsDipLimit);

/// <summary>A candidate together with whether the ranking put it below the dip limit (Req. 13.9).</summary>
/// <param name="Candidate">The candidate.</param>
/// <param name="BelowDipLimit">True when no candidate passed the limit and this one is listed as the nearest anyway.</param>
public sealed record RankedEntry(RankedCandidate Candidate, bool BelowDipLimit);

/// <summary>
/// The candidate ordering (Req. 13.4–13.9): candidates that pass the dip limit come first — and when none does, the
/// nearest to the −3.5 dB limit leads — then by Margin descending, worst-case Largura_30 descending, then median Largura_30
/// descending. The near-tie group (Req. 13.5) is formed AGAINST THE LEADER before the final order is laid down: every
/// candidate whose Margin is within 0.02 octave of the leader's and whose median loss is within 0.1 dB of it is a near tie,
/// and the whole group is ordered among itself by the smaller |τ|, then by the normal polarity (Req. 13.6), then by the
/// ordinal key — so a candidate 0.01 octave worse than the leader is not separated from it by the exact comparison. The
/// result is the same for any permutation of the input.
/// </summary>
public static class CandidateRanking
{
    /// <summary>Orders <paramref name="candidates"/>, flagging each one that is listed only because none passed the dip
    /// limit.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="candidates"/> is null or holds a null.</exception>
    public static IReadOnlyList<RankedEntry> Rank(IEnumerable<RankedCandidate> candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);

        var all = new List<RankedCandidate>(candidates);
        for (int i = 0; i < all.Count; i++)
        {
            ArgumentNullException.ThrowIfNull(all[i]);
        }

        if (all.Count == 0)
        {
            return Array.Empty<RankedEntry>();
        }

        bool anyPasses = false;
        for (int i = 0; i < all.Count; i++)
        {
            if (all[i].MeetsDipLimit)
            {
                anyPasses = true;
                break;
            }
        }

        // The leader is the best candidate by the exact order; the near-tie group is then built around IT, not around
        // whatever the exact comparison happened to put second.
        RankedCandidate leader = all[0];
        for (int i = 1; i < all.Count; i++)
        {
            if (CompareBase(all[i], leader, anyPasses) < 0)
            {
                leader = all[i];
            }
        }

        // The near-tie group: the leader plus every candidate within the tolerances OF THE LEADER. Inside the group the
        // tie rules decide; outside it, the exact order does, and the group as a whole stays ahead of every non-member.
        var nearTies = new List<RankedCandidate>();
        var others = new List<RankedCandidate>(all.Count);
        for (int i = 0; i < all.Count; i++)
        {
            if (ReferenceEquals(all[i], leader) || NearTie(all[i], leader))
            {
                nearTies.Add(all[i]);
            }
            else
            {
                others.Add(all[i]);
            }
        }

        nearTies.Sort(ByTieBreak);
        others.Sort((left, right) => CompareBase(left, right, anyPasses));

        var ranked = new List<RankedEntry>(all.Count);
        for (int i = 0; i < nearTies.Count; i++)
        {
            ranked.Add(new RankedEntry(nearTies[i], !nearTies[i].MeetsDipLimit));
        }

        for (int i = 0; i < others.Count; i++)
        {
            ranked.Add(new RankedEntry(others[i], !others[i].MeetsDipLimit));
        }

        return Array.AsReadOnly(ranked.ToArray());
    }

    // Everything the deterministic order asks of a candidate, minus the tie rules: dip passers first (or, with none, the
    // candidate nearest the −3.5 dB limit), then Margin, worst width and median width, all descending.
    private static int CompareBase(RankedCandidate left, RankedCandidate right, bool anyPasses)
    {
        if (left.MeetsDipLimit != right.MeetsDipLimit && anyPasses)
        {
            return left.MeetsDipLimit ? -1 : 1;
        }

        int byMargin = right.MarginOct.CompareTo(left.MarginOct);
        if (byMargin != 0)
        {
            return byMargin;
        }

        int byWorst = right.WorstWidthOct.CompareTo(left.WorstWidthOct);
        if (byWorst != 0)
        {
            return byWorst;
        }

        int byMedian = right.MedianWidthOct.CompareTo(left.MedianWidthOct);
        if (byMedian != 0)
        {
            return byMedian;
        }

        if (!anyPasses)
        {
            // With no candidate inside the dip limit, the one CLOSEST to it (−3.5 dB) leads among equals: the dip is a
            // floor, so a candidate at −3.4 dB is nearer than one at −6 dB, and the comparison is on the distance.
            int byDistance = Math.Abs(left.MedianDipDb - JunctionConstants.DipLimitDb)
                .CompareTo(Math.Abs(right.MedianDipDb - JunctionConstants.DipLimitDb));
            if (byDistance != 0)
            {
                return byDistance;
            }
        }

        return 0;
    }

    // A near tie of Req. 13.5, measured against the leader: the Margins within 0.02 octave and the median losses within
    // 0.1 dB. A candidate that fails the dip limit while the leader passes it (or the reverse) is not a near tie: the dip
    // verdict outranks the tolerances.
    private static bool NearTie(RankedCandidate candidate, RankedCandidate leader) =>
        candidate.MeetsDipLimit == leader.MeetsDipLimit &&
        Math.Abs(candidate.MarginOct - leader.MarginOct) < JunctionConstants.NearTieMarginOct &&
        Math.Abs(candidate.MedianLossDb - leader.MedianLossDb) < JunctionConstants.NearTieLossDb;

    // Within a near tie: the smaller |τ| first, then the normal polarity (Req. 13.5, 13.6), then the ordinal key.
    private static int ByTieBreak(RankedCandidate left, RankedCandidate right)
    {
        int byDelay = Math.Abs(left.DelayTicks).CompareTo(Math.Abs(right.DelayTicks));
        if (byDelay != 0)
        {
            return byDelay;
        }

        if (left.Invert != right.Invert)
        {
            return left.Invert ? 1 : -1;
        }

        return string.CompareOrdinal(left.Key, right.Key);
    }
}
