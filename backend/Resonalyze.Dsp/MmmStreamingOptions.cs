namespace Resonalyze.Dsp;

/// <summary>
/// What an MMM stream (moving microphone method) is accumulated with: the analysis window and its overlap, the window
/// function, and the two continuity limits — the level below which a sample counts as digital silence and how long such a
/// run must be to be a dropout. The band grid is fixed to <see cref="SpatialAverage.BuildGrid"/>, so an MMM curve lands on
/// the same frequencies as every other curve of the app.
/// <para>Frames are aligned to the first sample pushed and advance by <see cref="HopSamples"/>, so a stream pushed in
/// blocks of any size yields the same frames as the same stream pushed at once.</para>
/// </summary>
public sealed record MmmStreamingOptions
{
    /// <summary>The window length used when the caller names none: 8192 samples (about 171 ms at 48 kHz).</summary>
    public const int DefaultFrameLengthSamples = 8192;

    /// <summary>Half-window overlap by default: every sample but the first and last hop lands in two frames.</summary>
    public const double DefaultOverlapFraction = 0.5;

    /// <summary>Above 95% the hop is a handful of samples and the frames stop being independent evidence.</summary>
    public const double MaximumOverlapFraction = 0.95;

    /// <summary>The shortest window accepted: below it a band of the app grid holds no bin at 48 kHz.</summary>
    public const int MinimumFrameLengthSamples = 256;

    /// <param name="sampleRateHz">The rate of the stream, in Hz.</param>
    /// <param name="frameLengthSamples">The window length in samples; a power of two, 8192 when null.</param>
    /// <param name="overlapFraction">How much of each frame the next one repeats, from 0 to 0.95; 0.5 when null.</param>
    /// <param name="window">The window function; <see cref="WindowType.Hann"/> by default.</param>
    /// <param name="silenceFloor">Samples at or below this magnitude in absolute value count as digital silence; 0 (exact
    /// zeros only) by default, so a quiet but real noise floor is never mistaken for a dropout.</param>
    /// <param name="silenceDropoutSamples">How many consecutive silent samples make a dropout; half a window by default.</param>
    /// <exception cref="ArgumentOutOfRangeException">A number is outside its range.</exception>
    /// <exception cref="ArgumentException">The window length is not a power of two.</exception>
    public MmmStreamingOptions(
        int sampleRateHz,
        int? frameLengthSamples = null,
        double overlapFraction = DefaultOverlapFraction,
        WindowType window = WindowType.Hann,
        double silenceFloor = 0.0,
        int? silenceDropoutSamples = null)
    {
        int frameLength = frameLengthSamples ?? DefaultFrameLengthSamples;
        if (sampleRateHz <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(sampleRateHz), sampleRateHz, "A taxa da sessão precisa ser maior que zero.");
        }

        if (frameLength < MinimumFrameLengthSamples)
        {
            throw new ArgumentOutOfRangeException(
                nameof(frameLengthSamples),
                frameLength,
                $"A janela precisa ter pelo menos {MinimumFrameLengthSamples} amostras.");
        }

        if ((frameLength & (frameLength - 1)) != 0)
        {
            throw new ArgumentException(
                "A janela precisa ter um número de amostras que seja potência de dois.", nameof(frameLengthSamples));
        }

        if (!double.IsFinite(overlapFraction) || overlapFraction < 0.0 || overlapFraction > MaximumOverlapFraction)
        {
            throw new ArgumentOutOfRangeException(
                nameof(overlapFraction),
                overlapFraction,
                $"A sobreposição precisa ficar entre 0 e {MaximumOverlapFraction.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}.");
        }

        if (!Enum.IsDefined(window))
        {
            throw new ArgumentOutOfRangeException(nameof(window), window, "A função de janela informada não é válida.");
        }

        if (!double.IsFinite(silenceFloor) || silenceFloor < 0.0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(silenceFloor), silenceFloor, "O piso de silêncio precisa ser um número finito maior ou igual a zero.");
        }

        int silenceSamples = silenceDropoutSamples ?? Math.Max(1, frameLength / 2);
        if (silenceSamples < 1 || silenceSamples > frameLength)
        {
            throw new ArgumentOutOfRangeException(
                nameof(silenceDropoutSamples),
                silenceSamples,
                "O trecho de silêncio que conta como falha precisa caber entre uma amostra e uma janela.");
        }

        SampleRateHz = sampleRateHz;
        FrameLengthSamples = frameLength;
        OverlapFraction = overlapFraction;
        Window = window;
        SilenceFloor = silenceFloor;
        SilenceDropoutSamples = silenceSamples;
    }

    /// <summary>The rate of the stream, in Hz.</summary>
    public int SampleRateHz { get; }

    /// <summary>The window length in samples.</summary>
    public int FrameLengthSamples { get; }

    /// <summary>How much of each frame the next one repeats.</summary>
    public double OverlapFraction { get; }

    /// <summary>The window function.</summary>
    public WindowType Window { get; }

    /// <summary>The magnitude at or below which a sample counts as digital silence.</summary>
    public double SilenceFloor { get; }

    /// <summary>How many consecutive silent samples make a dropout.</summary>
    public int SilenceDropoutSamples { get; }

    /// <summary>The distance between two consecutive frame starts, in samples.</summary>
    public int HopSamples => Math.Max(
        1,
        (int)Math.Round(FrameLengthSamples * (1.0 - OverlapFraction), MidpointRounding.AwayFromZero));

    /// <summary>How far a frame advances in seconds.</summary>
    public double HopSeconds => HopSamples / (double)SampleRateHz;

    /// <summary>The width of one FFT bin, in Hz.</summary>
    public double BinWidthHz => SampleRateHz / (double)FrameLengthSamples;
}
