using System.Numerics;
using MathNet.Numerics.IntegralTransforms;

namespace Resonalyze.Dsp;

/// <summary>One continuity failure found while accumulating: where it starts, how long it runs and why.</summary>
/// <param name="StartSample">The index of the first sample of the failed stretch, from the start of the stream.</param>
/// <param name="LengthSamples">How many samples the failed stretch runs for.</param>
/// <param name="Reason">Why the stretch was excluded, as <see cref="MmmStreamingAccumulator.DropoutReasons"/> names it.</param>
public sealed record MmmDropout(
    long StartSample,
    int LengthSamples,
    string Reason);

/// <summary>One decided window of an MMM stream: when it starts, its RMS level and whether it entered the accumulation.</summary>
/// <param name="StartSample">The index of the window's first sample, from the start of the stream.</param>
/// <param name="TimeSeconds">When the window starts, in seconds from the start of the stream.</param>
/// <param name="LevelDbfs">The window's RMS level, in dBFS (10·log10 of the mean square); null for digital silence,
/// which has no finite level and must not be written as −∞.</param>
/// <param name="Continuous">True when the window was accumulated; false when a dropout excluded it whole.</param>
public sealed record MmmFrameLevel(
    long StartSample,
    double TimeSeconds,
    double? LevelDbfs,
    bool Continuous);

/// <summary>
/// The moving-microphone accumulator (T21.1): periodic noise streamed in blocks of any size, cut into overlapping
/// windows, each window's power added per band of the app grid. A dropout — a run of digital silence at least
/// <see cref="MmmStreamingOptions.SilenceDropoutSamples"/> long, or a non-finite sample — excludes every window that
/// touches it, whole, so a failure never contaminates the neighbours' accumulation; the excluded stretch is reported,
/// not hidden.
/// <para>Frames are aligned to the first sample pushed and advance by the hop, so the same stream pushed in different
/// block sizes yields the same frames. A frame is decided only once <see cref="MmmStreamingOptions.SilenceDropoutSamples"/>
/// samples after its end have been scanned (or <see cref="Complete"/> is called), because a silent run that starts in
/// the frame's tail is a dropout only once it grows past the limit. The accumulator is not thread-safe: one owner, one
/// thread.</para>
/// </summary>
public sealed class MmmStreamingAccumulator
{
    /// <summary>Why a stretch was excluded, as <see cref="MmmDropout.Reason"/> carries it.</summary>
    public static class DropoutReasons
    {
        /// <summary>A run of digital silence at least <see cref="MmmStreamingOptions.SilenceDropoutSamples"/> long.</summary>
        public const string Silence = "silence";

        /// <summary>A sample that is not a number or an infinity, which would poison every band it lands in.</summary>
        public const string NonFinite = "nonFinite";
    }

    /// <summary>The half-width of the band each grid point reads, in octaves: a 1/24-octave band each side.</summary>
    private static readonly double BandHalfRatio = Math.Pow(2.0, 1.0 / 48.0);

    private readonly MmmStreamingOptions options;
    private readonly double[] window;
    private readonly Complex[] spectrum;
    private readonly double[] framePower;
    private readonly double[] bandPower;
    private readonly int[] bandSamples;
    private readonly double[] grid;
    private readonly double[] gridLow;
    private readonly double[] gridHigh;
    private readonly double powerNormalization;
    private readonly List<MmmFrameLevel> frameLevels = [];
    private readonly List<double[]> acceptedFrameBands = [];

    // Samples from bufferStartSample on, kept until the frames that read them are decided. The buffer grows if a
    // caller pushes a very large block at once and compacts once the frames are decided.
    private double[] buffer;
    private int bufferCount;
    private long bufferStartSample;
    private long nextFrameStart;

    private long totalSamples;
    private long acceptedSamples;
    private int acceptedFrames;
    private int excludedFrames;
    private readonly List<MmmDropout> dropouts = [];
    private int firstRelevantDropout;
    private bool completed;

    // The continuity scan: the run of silent or non-finite samples that ends at the last sample pushed.
    private int runLength;
    private long runStart;
    private bool runIsSilence;
    private bool runIsNonFinite;

    /// <param name="options">What the stream is accumulated with.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is null.</exception>
    public MmmStreamingAccumulator(MmmStreamingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        this.options = options;

        window = Windowing.CreateAnalysisWindow(options.Window, options.FrameLengthSamples);
        spectrum = new Complex[options.FrameLengthSamples];
        framePower = new double[options.FrameLengthSamples / 2];
        grid = SpatialAverage.BuildGrid().ToArray();
        gridLow = new double[grid.Length];
        gridHigh = new double[grid.Length];
        for (int band = 0; band < grid.Length; band++)
        {
            // The app grid is a display grid: its 1024 points are about 1/102 octave apart, narrower than the main lobe
            // of any usable window. Each point therefore reads a 1/24-octave band centred on it — wide enough to hold a
            // tone's whole lobe, narrow enough that the band an octave away rejects it.
            gridLow[band] = grid[band] / BandHalfRatio;
            gridHigh[band] = grid[band] * BandHalfRatio;
        }

        // Parseval, with Fourier.Forward unscaled (the Matlab convention): the single-sided sum of |X_k|² (interior
        // bins doubled) is N·Σ w²s². Dividing by N·Σw² recovers the signal's own mean square in the band, so a band's
        // level is in dBFS on the same scale as FrameLevelDbfs (−3.01 dBFS for a full-scale sine) and does not depend
        // on the window length.
        double windowEnergy = 0.0;
        for (int i = 0; i < window.Length; i++)
        {
            windowEnergy += window[i] * window[i];
        }

        powerNormalization = windowEnergy > 0.0 ? 1.0 / (options.FrameLengthSamples * windowEnergy) : 1.0;

        bandPower = new double[grid.Length];
        bandSamples = new int[grid.Length];
        buffer = new double[options.FrameLengthSamples + options.SilenceDropoutSamples + 64];
    }

    /// <summary>The options the accumulator was built with.</summary>
    public MmmStreamingOptions Options => options;

    /// <summary>Every sample pushed so far, accepted or not.</summary>
    public long TotalSamples => totalSamples;

    /// <summary>Every sample of a window that was accumulated.</summary>
    public long AcceptedSamples => acceptedSamples;

    /// <summary>Windows whose power entered the accumulation.</summary>
    public int AcceptedFrames => acceptedFrames;

    /// <summary>Windows excluded whole because they touched a failed stretch.</summary>
    public int ExcludedFrames => excludedFrames;

    /// <summary>The continuity failures found so far, in stream order.</summary>
    public IReadOnlyList<MmmDropout> Dropouts => dropouts;

    /// <summary>Every decided window, in stream order, with its level and whether it was accumulated.</summary>
    public IReadOnlyList<MmmFrameLevel> FrameLevels => frameLevels;

    /// <summary>True when no window was accumulated yet.</summary>
    public bool IsEmpty => acceptedFrames == 0;

    /// <summary>
    /// Pushes one block of samples. The block is scanned for continuity, cut into windows and accumulated; a stretch
    /// that fails continuity excludes every window that touches it, whole.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="block"/> is null.</exception>
    /// <exception cref="InvalidOperationException"><see cref="Complete"/> was already called.</exception>
    public void Push(ReadOnlySpan<float> block)
    {
        if (completed)
        {
            throw new InvalidOperationException("A sessão já foi encerrada: não recebe mais amostras.");
        }

        if (block.Length == 0)
        {
            return;
        }

        EnsureCapacity(bufferCount + block.Length);
        foreach (float sample in block)
        {
            ScanSample(sample);
            buffer[bufferCount++] = sample;
        }

        DecideFrames(complete: false);
    }

    /// <summary>
    /// Ends the stream: the trailing run is closed and the frames still waiting for lookahead are decided — a window
    /// shorter than the configured length is not evidence and is discarded. After this call the accumulator takes no
    /// more samples.
    /// </summary>
    public void Complete()
    {
        if (completed)
        {
            return;
        }

        completed = true;
        CloseRun();
        DecideFrames(complete: true);
    }

    /// <summary>
    /// The accumulated power per band of the app grid, in dB re the window's mean-square: 10·log10 of the mean power of
    /// the accepted windows. NaN in a band no accepted window measured.
    /// </summary>
    public double[] BandLevelsDb()
    {
        var levels = new double[grid.Length];
        for (int band = 0; band < grid.Length; band++)
        {
            levels[band] = bandSamples[band] == 0
                ? double.NaN
                : 10.0 * Math.Log10(bandPower[band]);
        }

        return levels;
    }

    /// <summary>The accumulated mean power per band, in the window's mean-square units; 0 where nothing was measured.</summary>
    public double[] BandMeanPower()
    {
        var power = new double[grid.Length];
        for (int band = 0; band < grid.Length; band++)
        {
            power[band] = bandSamples[band] == 0 ? 0.0 : bandPower[band];
        }

        return power;
    }

    /// <summary>
    /// The accepted windows grouped into sub-averages of <paramref name="framesPerSubAverage"/> windows each, as the
    /// spatial dispersion reads them: each sub-average is the power mean of its windows per band, in dB, with NaN where
    /// none of its windows measured the band. The last group may be shorter. Empty when no window was accepted.
    /// </summary>
    /// <param name="framesPerSubAverage">How many windows make one sub-average; at least 1.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="framesPerSubAverage"/> is below 1.</exception>
    public IReadOnlyList<double[]> SubAveragesDb(int framesPerSubAverage)
    {
        if (framesPerSubAverage < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(framesPerSubAverage), framesPerSubAverage, "Cada sub-média precisa de pelo menos uma janela.");
        }

        var groups = new List<double[]>();
        var power = new double[grid.Length];
        var count = new int[grid.Length];
        int inGroup = 0;
        foreach (double[] frameBands in acceptedFrameBands)
        {
            for (int band = 0; band < grid.Length; band++)
            {
                if (double.IsFinite(frameBands[band]) && frameBands[band] >= 0.0)
                {
                    power[band] += frameBands[band];
                    count[band]++;
                }
            }

            if (++inGroup == framesPerSubAverage)
            {
                groups.Add(ToLevels(power, count));
                Array.Clear(power);
                Array.Clear(count);
                inGroup = 0;
            }
        }

        if (inGroup > 0)
        {
            groups.Add(ToLevels(power, count));
        }

        return groups;
    }

    /// <summary>
    /// How many accepted windows measured each band in each sub-average of <paramref name="framesPerSubAverage"/>
    /// windows, matching the groups returned by <see cref="SubAveragesDb"/>.
    /// </summary>
    /// <param name="framesPerSubAverage">How many windows make one sub-average; at least 1.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="framesPerSubAverage"/> is below 1.</exception>
    public IReadOnlyList<int[]> SubAverageCounts(int framesPerSubAverage)
    {
        if (framesPerSubAverage < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(framesPerSubAverage), framesPerSubAverage, "Cada sub-média precisa de pelo menos uma janela.");
        }

        var groups = new List<int[]>();
        var count = new int[grid.Length];
        int inGroup = 0;
        foreach (double[] frameBands in acceptedFrameBands)
        {
            for (int band = 0; band < grid.Length; band++)
            {
                if (double.IsFinite(frameBands[band]) && frameBands[band] >= 0.0)
                {
                    count[band]++;
                }
            }

            if (++inGroup == framesPerSubAverage)
            {
                groups.Add(count);
                count = new int[grid.Length];
                inGroup = 0;
            }
        }

        if (inGroup > 0)
        {
            groups.Add(count);
        }

        return groups;
    }

    private double[] ToLevels(double[] power, int[] count)
    {
        var levels = new double[grid.Length];
        for (int band = 0; band < grid.Length; band++)
        {
            levels[band] = count[band] == 0 ? double.NaN : 10.0 * Math.Log10(power[band] / count[band]);
        }

        return levels;
    }

    private void EnsureCapacity(int required)
    {
        if (required <= buffer.Length)
        {
            return;
        }

        var grown = new double[Math.Max(required, buffer.Length * 2)];
        Array.Copy(buffer, grown, bufferCount);
        buffer = grown;
    }

    private void ScanSample(double sample)
    {
        totalSamples++;
        bool isNonFinite = !double.IsFinite(sample);
        bool isSilent = !isNonFinite && Math.Abs(sample) <= options.SilenceFloor;
        if (!isNonFinite && !isSilent)
        {
            CloseRun();
            return;
        }

        // A run continues while the samples keep failing in the same way; a different failure starts a new run.
        bool sameRun = runLength > 0 && (isNonFinite ? runIsNonFinite : runIsSilence);
        if (!sameRun)
        {
            CloseRun();
            runStart = totalSamples - 1;
            runIsNonFinite = isNonFinite;
            runIsSilence = isSilent;
        }

        runLength++;
    }

    private void CloseRun()
    {
        if (runLength == 0)
        {
            return;
        }

        if (runIsNonFinite || runLength >= options.SilenceDropoutSamples)
        {
            dropouts.Add(new MmmDropout(
                runStart,
                runLength,
                runIsNonFinite ? DropoutReasons.NonFinite : DropoutReasons.Silence));
        }

        runLength = 0;
        runIsSilence = false;
        runIsNonFinite = false;
    }

    private void DecideFrames(bool complete)
    {
        int length = options.FrameLengthSamples;
        int lookahead = options.SilenceDropoutSamples;
        while (nextFrameStart + length <= totalSamples &&
               (complete || totalSamples >= nextFrameStart + length + lookahead))
        {
            long frameStart = nextFrameStart;
            long frameEnd = frameStart + length - 1;
            bool continuous = !TouchesDropout(frameStart, frameEnd);
            double? levelDbfs = FrameLevelDbfs(buffer, (int)(frameStart - bufferStartSample), length);
            frameLevels.Add(new MmmFrameLevel(
                frameStart,
                frameStart / (double)options.SampleRateHz,
                levelDbfs,
                continuous));
            if (continuous)
            {
                AccumulateFrame((int)(frameStart - bufferStartSample));
                acceptedFrames++;
                acceptedSamples += length;
            }
            else
            {
                excludedFrames++;
            }

            nextFrameStart += options.HopSamples;
        }

        Compact();
    }

    // The window's RMS level, in dBFS: 10·log10 of the mean square of its samples; null for digital silence or any
    // non-finite sample (writing ±∞ or NaN would break JSON serialization).
    private static double? FrameLevelDbfs(double[] samples, int offset, int length)
    {
        double sum = 0.0;
        for (int i = 0; i < length; i++)
        {
            double sample = samples[offset + i];
            if (!double.IsFinite(sample))
            {
                return null;
            }

            sum += sample * sample;
        }

        if (!double.IsFinite(sum))
        {
            return null;
        }

        double meanSquare = sum / length;
        if (!double.IsFinite(meanSquare) || meanSquare <= 0.0)
        {
            return null;
        }

        double level = 10.0 * Math.Log10(meanSquare);
        return double.IsFinite(level) ? level : null;
    }

    private bool TouchesDropout(long frameStart, long frameEnd)
    {
        // A dropout that ended before this frame can never touch a later frame.
        while (firstRelevantDropout < dropouts.Count &&
               dropouts[firstRelevantDropout].StartSample + dropouts[firstRelevantDropout].LengthSamples - 1 < frameStart)
        {
            firstRelevantDropout++;
        }

        for (int i = firstRelevantDropout; i < dropouts.Count; i++)
        {
            MmmDropout dropout = dropouts[i];
            if (dropout.StartSample > frameEnd)
            {
                break;
            }

            if (dropout.StartSample + dropout.LengthSamples - 1 >= frameStart)
            {
                return true;
            }
        }

        // The open run has not closed yet: a run that overlaps the frame and has already failed is a dropout in the
        // making. A shorter silent run is not a dropout unless it grows past the limit, which the lookahead rules out
        // for a frame being decided.
        if (runLength > 0 && (runIsNonFinite || runLength >= options.SilenceDropoutSamples))
        {
            long runEnd = runStart + runLength - 1;
            if (runStart <= frameEnd && runEnd >= frameStart)
            {
                return true;
            }
        }

        return false;
    }

    private void Compact()
    {
        long keepFrom = nextFrameStart;
        if (keepFrom <= bufferStartSample)
        {
            return;
        }

        int drop = (int)Math.Min(keepFrom - bufferStartSample, bufferCount);
        if (drop > 0)
        {
            Array.Copy(buffer, drop, buffer, 0, bufferCount - drop);
            bufferCount -= drop;
            bufferStartSample += drop;
        }
    }

    private void AccumulateFrame(int offset)
    {
        int length = options.FrameLengthSamples;
        for (int i = 0; i < length; i++)
        {
            spectrum[i] = new Complex(buffer[offset + i] * window[i], 0.0);
        }

        Fourier.Forward(spectrum, FourierOptions.Matlab);

        // Single-sided power per bin, normalized by Parseval so that the sum over a band is the signal's mean square in
        // that band (dBFS, the same scale as FrameLevelDbfs): 2|X_k|² / (N·Σw²) for the interior bins, which are the
        // only ones the bands read.
        int binCount = length / 2;
        for (int bin = 0; bin < binCount; bin++)
        {
            framePower[bin] = 2.0 * spectrum[bin].Magnitude * spectrum[bin].Magnitude * powerNormalization;
        }

        // The frame's own band powers, kept for the sub-averages the spatial dispersion reads.
        var frameBands = new double[grid.Length];

        // Each band sums the normalized bin powers between its edges, so the band's level is the power in a fixed
        // 1/24-octave band and does not depend on the window length; a band narrower than the bin spacing reads the bin
        // it sits in.
        double binWidth = options.BinWidthHz;
        double nyquistHz = options.SampleRateHz * 0.5;
        int highestBin = binCount - 1;
        for (int band = 0; band < grid.Length; band++)
        {
            // Bands at or above Nyquist have no physical spectral content in a stream at SampleRateHz.
            if (grid[band] >= nyquistHz || gridLow[band] >= nyquistHz)
            {
                frameBands[band] = double.NaN;
                continue;
            }

            int firstBin = (int)Math.Ceiling(gridLow[band] / binWidth);
            int lastBin = (int)Math.Floor(gridHigh[band] / binWidth);
            firstBin = Math.Max(firstBin, 1);
            lastBin = Math.Min(lastBin, highestBin);
            if (firstBin > lastBin)
            {
                int nearest = (int)Math.Round(grid[band] / binWidth);
                if (nearest < 1 || nearest > highestBin)
                {
                    frameBands[band] = double.NaN;
                    continue;
                }

                firstBin = nearest;
                lastBin = nearest;
            }

            double power = 0.0;
            for (int bin = firstBin; bin <= lastBin; bin++)
            {
                power += framePower[bin];
            }

            if (double.IsFinite(power) && power >= 0.0)
            {
                frameBands[band] = power;

                // Running mean, not a sum divided at the end: identical windows then preserve the RMS exactly, because
                // mean + (p − mean)/n is p to the last bit whenever p equals the mean so far. Valid zero-power
                // readings still enter the denominator so the linear power average is unbiased.
                int count = ++bandSamples[band];
                bandPower[band] += (power - bandPower[band]) / count;
            }
            else
            {
                frameBands[band] = double.NaN;
            }
        }

        acceptedFrameBands.Add(frameBands);
    }
}
