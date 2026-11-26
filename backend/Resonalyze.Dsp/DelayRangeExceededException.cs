namespace Resonalyze.Dsp;

/// <summary>The engine's refusal of an alignment wider than the device's delay range: with the earliest channel at 0 ms,
/// <see cref="Channel"/> would need <see cref="RequiredDelayMs"/>, past <see cref="MaxDelayMs"/>. Clamping would break the
/// relations the alignment found, so the run stops; callers that know the device report the channel and the excess.</summary>
public sealed class DelayRangeExceededException : InvalidOperationException
{
    public DelayRangeExceededException(IAlignmentChannel channel, double requiredDelayMs, double maxDelayMs)
        : base(
            "The proposed alignment does not fit the DSP delay range: " +
            $"{channel?.Name} needs {requiredDelayMs:0.00} ms with the " +
            $"earliest channel at 0, but the limit is {maxDelayMs:0.##} ms. " +
            "The measured spread between the earliest and latest channels " +
            "is wider than the DSP can realize.")
    {
        ArgumentNullException.ThrowIfNull(channel);
        Channel = channel;
        RequiredDelayMs = requiredDelayMs;
        MaxDelayMs = maxDelayMs;
    }

    /// <summary>The channel with the widest delay of the refused proposal.</summary>
    public IAlignmentChannel Channel { get; }

    /// <summary>That channel's delay with the earliest channel at 0 ms, on the engine's 0.01 ms grid.</summary>
    public double RequiredDelayMs { get; }

    /// <summary>The ceiling the run was given.</summary>
    public double MaxDelayMs { get; }
}
