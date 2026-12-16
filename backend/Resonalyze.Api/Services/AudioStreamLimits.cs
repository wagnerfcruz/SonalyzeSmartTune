using Resonalyze.Audio;

namespace Resonalyze.Api.Services;

/// <summary>
/// How many output channels a duplex stream really opens for a playback selection, and which of them a selection may name
/// (Req. 8.1).
/// </summary>
/// <remarks>
/// The validation and the stream used to disagree: the request was checked against the interface's ANNOUNCED output count
/// while the stream clamps to eight channels and opens at least two, so a device that announces twelve outputs accepted an
/// index the opened stream does not carry — and the sample then went nowhere, silently. Both sides now read this one rule,
/// so a selection the validation accepts is a selection the stream can play.
/// </remarks>
public static class AudioStreamLimits
{
    /// <summary>The most output channels a duplex stream opens, whatever the interface announces.</summary>
    public const int MaxOpenedOutputChannels = 8;

    /// <summary>The fewest a stream opens: the stereo pair the dual selection plays on.</summary>
    public const int MinOpenedOutputChannels = 2;

    /// <summary>
    /// The output channels the stream opens for <paramref name="playbackChannel"/> on an interface that announces
    /// <paramref name="outputs"/>. A selection naming an index opens through that index; the dual/stereo selections open the
    /// pair; and the stream never opens more than <see cref="MaxOpenedOutputChannels"/> nor fewer than
    /// <see cref="MinOpenedOutputChannels"/> — the rule the PortAudio backend builds its buffer with.
    /// </summary>
    /// <param name="playbackChannel">The playback selection, as the request carries it.</param>
    /// <param name="outputs">How many outputs the interface announces.</param>
    public static int OpenedOutputChannels(PlaybackChannel playbackChannel, int outputs)
    {
        int hardware = Math.Clamp(outputs, 1, MaxOpenedOutputChannels);
        int target = (int)playbackChannel;
        return Math.Clamp(Math.Max(MinOpenedOutputChannels, target + 1), 1, hardware);
    }

    /// <summary>
    /// True when <paramref name="outputChannel"/> is a channel the opened stream can carry: a named index must sit inside
    /// the opened channels, and of the negative selections only <see cref="PlaybackChannel.DualStereo"/> is a routing the
    /// backend resolves on its own.
    /// </summary>
    /// <remarks>
    /// An interface that announces no output at all carries nothing, and a negative selection other than the dual stereo
    /// one is not a routing the backend knows: it used to be accepted because every negative value was read as "the
    /// backend decides", so a request naming <c>-2</c> passed validation and the sample then went nowhere.
    /// </remarks>
    /// <param name="outputChannel">The output channel the request names, or a negative selection.</param>
    /// <param name="outputs">How many outputs the interface announces.</param>
    public static bool CarriesOutput(int outputChannel, int outputs)
    {
        if (outputs <= 0)
        {
            return false;
        }

        if (outputChannel < 0)
        {
            // Only the dual stereo routing is resolved by the backend, and only on an interface that has the pair.
            return outputChannel == (int)PlaybackChannel.DualStereo && outputs >= MinOpenedOutputChannels;
        }

        return outputChannel < OpenedOutputChannels((PlaybackChannel)outputChannel, outputs);
    }
}