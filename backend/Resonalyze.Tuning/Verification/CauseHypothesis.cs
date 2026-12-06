namespace Resonalyze.Tuning.Verification;

/// <summary>The kinds of mistake a run of sums can reveal (Req. 23.3), in the design's own order.</summary>
public enum CauseKind
{
    /// <summary>A delay typed wrong: a factor of ten, a digit swap, a tenth of a millisecond or a whole one.</summary>
    TypoDelay = 0,

    /// <summary>An output gain typed wrong.</summary>
    TypoGain = 1,

    /// <summary>A crossover frequency typed wrong.</summary>
    TypoFrequency = 2,

    /// <summary>A channel's polarity inverted.</summary>
    Polarity = 3,

    /// <summary>The sums were taken in a different round: other metadata, or a common time shift.</summary>
    DifferentRound = 4,

    /// <summary>The microphone sat at another point, or the comparison read the wrong one.</summary>
    MicPosition = 5
}

/// <summary>
/// One suspected cause of the difference between the predicted and the measured sum (Req. 23.3): what was changed, on which
/// channel, how much of the error that change explains and how the error reads afterwards. The report orders these by the
/// fraction explained, so the first one is the likeliest cause.
/// </summary>
/// <param name="Kind">The kind of mistake.</param>
/// <param name="ChannelId">The channel the change applies to; null when it applies to every channel at once.</param>
/// <param name="Description">The hypothesis in Portuguese, with the numbers it was evaluated at.</param>
/// <param name="ExplainedFraction">
/// 1 − after/before, with both readings the RMS error over the sum's junction bands: 0 explains nothing, 1 explains the
/// difference completely.
/// </param>
/// <param name="ErrorBeforeDb">The RMS error the sums read before the change, in dB.</param>
/// <param name="ErrorAfterDb">The RMS error the sums read with the change applied, in dB.</param>
public sealed record CauseHypothesis(
    CauseKind Kind,
    string? ChannelId,
    string Description,
    double ExplainedFraction,
    double ErrorBeforeDb,
    double ErrorAfterDb);
