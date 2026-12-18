using Resonalyze.Dsp;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The MMM streaming accumulator (T21.1): identical repeated windows preserve the RMS exactly; a dropout excludes the
/// affected stretch whole, without contaminating neighbouring windows; the same stream pushed in different block sizes
/// yields the same accumulation.
/// </summary>
public sealed class MmmStreamingTests
{
    private const int SampleRate = 48_000;

    private static MmmStreamingOptions Options(
        int frameLength = 4096,
        double overlap = 0.5,
        double silenceFloor = 0.0,
        int? silenceDropoutSamples = null) =>
        new(SampleRate, frameLength, overlap, WindowType.Hann, silenceFloor, silenceDropoutSamples);

    private static float[] PeriodicNoise(int length, int seed = 42)
    {
        // One period of a low-crest multitone, repeated: the periodic noise the MMM session plays.
        const int period = 1024;
        var magnitudes = new double[period / 2 + 1];
        var random = new Random(seed);
        for (int k = 1; k < magnitudes.Length; k++)
        {
            magnitudes[k] = 1.0 / Math.Sqrt(k);
        }

        double[] one = PeriodicNoiseSynthesis.Synthesize(magnitudes, period, iterations: 20);
        var signal = new float[length];
        for (int i = 0; i < length; i++)
        {
            signal[i] = (float)one[i % period];
        }

        return signal;
    }

    [Fact]
    public void IdenticalRepeatedWindows_PreserveRmsExactly()
    {
        // The same window repeated N times: the accumulated mean power per band must equal the single window's power,
        // to the last bit, because every accepted frame contributes the same numbers. No overlap, so each push is one
        // frame and the count is the push count.
        MmmStreamingOptions options = Options(overlap: 0.0);
        var accumulator = new MmmStreamingAccumulator(options);

        float[] one = PeriodicNoise(options.FrameLengthSamples);
        accumulator.Push(one);
        accumulator.Complete();
        double[] first = accumulator.BandMeanPower();

        var repeatedAccumulator = new MmmStreamingAccumulator(options);
        repeatedAccumulator.Push(one);
        repeatedAccumulator.Push(one);
        repeatedAccumulator.Push(one);
        repeatedAccumulator.Complete();
        double[] repeated = repeatedAccumulator.BandMeanPower();

        Assert.Equal(3, repeatedAccumulator.AcceptedFrames);
        Assert.Equal(first.Length, repeated.Length);
        for (int band = 0; band < first.Length; band++)
        {
            Assert.Equal(first[band], repeated[band]);
        }
    }

    [Fact]
    public void SameStream_DifferentBlockSizes_YieldSameAccumulation()
    {
        float[] stream = PeriodicNoise(16_384);

        var whole = new MmmStreamingAccumulator(Options());
        whole.Push(stream);
        whole.Complete();

        var blocked = new MmmStreamingAccumulator(Options());
        for (int start = 0; start < stream.Length; start += 1_000)
        {
            blocked.Push(stream.AsSpan(start, Math.Min(1_000, stream.Length - start)));
        }

        blocked.Complete();

        Assert.Equal(whole.AcceptedFrames, blocked.AcceptedFrames);
        Assert.Equal(whole.TotalSamples, blocked.TotalSamples);
        double[] a = whole.BandMeanPower();
        double[] b = blocked.BandMeanPower();
        Assert.Equal(a.Length, b.Length);
        for (int band = 0; band < a.Length; band++)
        {
            Assert.Equal(a[band], b[band]);
        }
    }

    [Fact]
    public void Dropout_ExcludesTheAffectedStretch_WithoutContaminatingNeighbours()
    {
        // A stream of three windows' worth of noise with a silent gap in the middle window: the middle window is
        // excluded whole, the first and last stay, and the accumulation equals the same stream with the gap's samples
        // replaced by nothing — i.e. the neighbours' windows read the same as without the gap.
        MmmStreamingOptions options = Options(frameLength: 2048, overlap: 0.0, silenceDropoutSamples: 64);
        float[] noise = PeriodicNoise(3 * options.FrameLengthSamples);

        var clean = new MmmStreamingAccumulator(options);
        clean.Push(noise);
        clean.Complete();

        var gapped = new MmmStreamingAccumulator(options);
        var stream = (float[])noise.Clone();
        int gapStart = options.FrameLengthSamples + 100;
        int gapLength = 200;
        for (int i = gapStart; i < gapStart + gapLength; i++)
        {
            stream[i] = 0.0f;
        }

        gapped.Push(stream);
        gapped.Complete();

        // The gap is longer than the dropout limit, so it is reported.
        Assert.Single(gapped.Dropouts);
        MmmDropout dropout = gapped.Dropouts[0];
        Assert.Equal(gapStart, (int)dropout.StartSample);
        Assert.Equal(gapLength, dropout.LengthSamples);
        Assert.Equal(MmmStreamingAccumulator.DropoutReasons.Silence, dropout.Reason);

        // The middle window touched the gap and is excluded whole; the neighbours are not.
        Assert.Equal(3, clean.AcceptedFrames);
        Assert.Equal(2, gapped.AcceptedFrames);
        Assert.Equal(1, gapped.ExcludedFrames);

        // The neighbours' bands read exactly what the first and last windows alone read: the exclusion did not
        // contaminate them, and the gap's samples never entered the accumulation.
        var neighbours = new MmmStreamingAccumulator(options);
        neighbours.Push(noise.AsSpan(0, options.FrameLengthSamples));
        neighbours.Push(noise.AsSpan(2 * options.FrameLengthSamples, options.FrameLengthSamples));
        neighbours.Complete();
        double[] neighbourPower = neighbours.BandMeanPower();
        double[] gappedPower = gapped.BandMeanPower();
        Assert.Equal(2, neighbours.AcceptedFrames);
        for (int band = 0; band < neighbourPower.Length; band++)
        {
            Assert.Equal(neighbourPower[band], gappedPower[band]);
        }
    }

    [Fact]
    public void SilenceShorterThanTheLimit_IsNotADropout()
    {
        // A gap shorter than the configured limit is a real zero crossing of the signal, not a failure.
        MmmStreamingOptions options = Options(frameLength: 2048, overlap: 0.0, silenceDropoutSamples: 64);
        float[] noise = PeriodicNoise(2 * options.FrameLengthSamples);
        for (int i = 0; i < 32; i++)
        {
            noise[options.FrameLengthSamples + 200 + i] = 0.0f;
        }

        var accumulator = new MmmStreamingAccumulator(options);
        accumulator.Push(noise);
        accumulator.Complete();

        Assert.Empty(accumulator.Dropouts);
        Assert.Equal(2, accumulator.AcceptedFrames);
    }

    [Fact]
    public void NonFiniteSample_ExcludesItsWindowAndIsReported()
    {
        MmmStreamingOptions options = Options(frameLength: 2048, overlap: 0.0);
        float[] noise = PeriodicNoise(2 * options.FrameLengthSamples);
        noise[options.FrameLengthSamples + 10] = float.NaN;

        var accumulator = new MmmStreamingAccumulator(options);
        accumulator.Push(noise);
        accumulator.Complete();

        MmmDropout dropout = Assert.Single(accumulator.Dropouts);
        Assert.Equal(MmmStreamingAccumulator.DropoutReasons.NonFinite, dropout.Reason);
        Assert.Equal(1, accumulator.AcceptedFrames);
        Assert.Equal(1, accumulator.ExcludedFrames);
    }

    [Fact]
    public void OverlappingWindows_AccumulateEveryHop()
    {
        // With 50% overlap, a stream of two windows' worth of samples yields three frames: 0, hop, 2·hop.
        MmmStreamingOptions options = Options(frameLength: 2048, overlap: 0.5);
        float[] noise = PeriodicNoise(2 * options.FrameLengthSamples);

        var accumulator = new MmmStreamingAccumulator(options);
        accumulator.Push(noise);
        accumulator.Complete();

        Assert.Equal(options.FrameLengthSamples / 2, options.HopSamples);
        // 2·N samples with hop N/2: frames start at 0, N/2 and N — the last one needs N samples, so 3 frames.
        Assert.Equal(3, accumulator.AcceptedFrames);
        Assert.Equal(2 * options.FrameLengthSamples, (int)accumulator.TotalSamples);
    }

    [Fact]
    public void Complete_ClosesASilentRunThatEndsWithTheStream()
    {
        MmmStreamingOptions options = Options(frameLength: 2048, overlap: 0.0, silenceDropoutSamples: 64);
        float[] noise = PeriodicNoise(options.FrameLengthSamples);
        var stream = new float[options.FrameLengthSamples + 128];
        Array.Copy(noise, stream, noise.Length);
        // The stream ends with a silent run longer than the limit.
        for (int i = noise.Length; i < stream.Length; i++)
        {
            stream[i] = 0.0f;
        }

        var accumulator = new MmmStreamingAccumulator(options);
        accumulator.Push(stream);
        accumulator.Complete();

        Assert.Single(accumulator.Dropouts);
        Assert.Equal(1, accumulator.AcceptedFrames);
    }

    [Fact]
    public void Options_RejectInvalidValues()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new MmmStreamingOptions(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MmmStreamingOptions(SampleRate, frameLengthSamples: 128));
        Assert.Throws<ArgumentException>(() => new MmmStreamingOptions(SampleRate, frameLengthSamples: 1000));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MmmStreamingOptions(SampleRate, overlapFraction: 1.0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MmmStreamingOptions(SampleRate, overlapFraction: -0.1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MmmStreamingOptions(SampleRate, silenceFloor: -1.0));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new MmmStreamingOptions(SampleRate, frameLengthSamples: 2048, silenceDropoutSamples: 0));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new MmmStreamingOptions(SampleRate, frameLengthSamples: 2048, silenceDropoutSamples: 4096));
    }

    [Fact]
    public void BandLevelsDb_AreTheLogOfTheMeanPower()
    {
        MmmStreamingOptions options = Options(frameLength: 2048, overlap: 0.0);
        var accumulator = new MmmStreamingAccumulator(options);
        accumulator.Push(PeriodicNoise(options.FrameLengthSamples));

        double[] power = accumulator.BandMeanPower();
        double[] levels = accumulator.BandLevelsDb();
        Assert.Equal(power.Length, levels.Length);
        for (int band = 0; band < power.Length; band++)
        {
            if (power[band] > 0.0)
            {
                Assert.Equal(10.0 * Math.Log10(power[band]), levels[band], 12);
            }
        }
    }

    // AUDITORIA T21 — bloqueante 1: a pure 1 kHz tone must peak in the band that holds 1 kHz and be rejected strongly
    // elsewhere. With the previous half-step (√(f/20)) the band edges widened with frequency, so the 2 kHz band averaged
    // everything from 200 Hz to 20 kHz and a tone leaked across the whole range.
    [Fact]
    public void PureTone_PeaksInItsOwnBand_AndIsRejectedTwoOctavesAbove()
    {
        MmmStreamingOptions options = Options(frameLength: 8192, overlap: 0.0);
        var accumulator = new MmmStreamingAccumulator(options);
        accumulator.Push(Sine(1_000.0, options.FrameLengthSamples * 4));
        accumulator.Complete();

        double[] levels = accumulator.BandLevelsDb();
        IReadOnlyList<double> grid = SpatialAverage.BuildGrid();
        int at1k = NearestBand(grid, 1_000.0);
        int at2k = NearestBand(grid, 2_000.0);
        int at4k = NearestBand(grid, 4_000.0);

        Assert.True(double.IsFinite(levels[at1k]), "a banda de 1 kHz precisa ter nível.");
        Assert.True(
            levels[at2k] < levels[at1k] - 30.0,
            $"a banda de 2 kHz ({levels[at2k]:0.0} dB) precisa ficar mais de 30 dB abaixo da de 1 kHz ({levels[at1k]:0.0} dB).");
        Assert.True(
            levels[at4k] < levels[at1k] - 30.0,
            $"a banda de 4 kHz ({levels[at4k]:0.0} dB) precisa ficar mais de 30 dB abaixo da de 1 kHz ({levels[at1k]:0.0} dB).");

        // The peak is narrow: every band more than one octave away sits far below it.
        double peak = double.NegativeInfinity;
        foreach (double level in levels)
        {
            if (double.IsFinite(level))
            {
                peak = Math.Max(peak, level);
            }
        }

        Assert.Equal(levels[at1k], peak, 2);
    }

    // AUDITORIA T21 — bloqueante 3: the band level is in dBFS and does not depend on the window length. The same signal
    // analysed with 4096 and 8192 samples must read the same level at the tone's band, and that level must match the
    // window's own dBFS RMS for a full-scale sine (−3.01 dBFS).
    [Fact]
    public void BandLevel_IsIndependentOfWindowLength_AndMatchesTheSignalDbfs()
    {
        float[] signal = Sine(1_000.0, 16_384);

        double small = LevelAt(4096, signal, 1_000.0);
        double large = LevelAt(8192, signal, 1_000.0);

        Assert.Equal(small, large, 1.0);
        Assert.Equal(-3.0103, small, 0.5);
    }

    private static double LevelAt(int frameLength, float[] signal, double frequencyHz)
    {
        MmmStreamingOptions options = Options(frameLength: frameLength, overlap: 0.0);
        var accumulator = new MmmStreamingAccumulator(options);
        accumulator.Push(signal);
        accumulator.Complete();
        double[] levels = accumulator.BandLevelsDb();
        return levels[NearestBand(SpatialAverage.BuildGrid(), frequencyHz)];
    }

    // AUDITORIA T21 — bloqueante 2: digital silence has no finite level, so a frame of silence carries a null level
    // instead of −∞ (which System.Text.Json cannot write).
    [Fact]
    public void DigitalSilence_HasNoFiniteLevel()
    {
        MmmStreamingOptions options = Options(frameLength: 2048, overlap: 0.0, silenceDropoutSamples: 64);
        var signal = new float[2048 * 3];
        Array.Copy(Sine(1_000.0, 2048), signal, 2048);

        var accumulator = new MmmStreamingAccumulator(options);
        accumulator.Push(signal);
        accumulator.Complete();

        Assert.True(accumulator.FrameLevels.Count >= 2);
        Assert.NotNull(accumulator.FrameLevels[0].LevelDbfs);
        for (int i = 1; i < accumulator.FrameLevels.Count; i++)
        {
            Assert.Null(accumulator.FrameLevels[i].LevelDbfs);
        }
    }

    private static float[] Sine(double frequencyHz, int length)
    {
        var signal = new float[length];
        for (int i = 0; i < length; i++)
        {
            signal[i] = (float)Math.Sin(2.0 * Math.PI * frequencyHz * i / SampleRate);
        }

        return signal;
    }

    private static int NearestBand(IReadOnlyList<double> grid, double frequencyHz)
    {
        int nearest = 0;
        double best = double.PositiveInfinity;
        for (int band = 0; band < grid.Count; band++)
        {
            double distance = Math.Abs(Math.Log(grid[band] / frequencyHz));
            if (distance < best)
            {
                best = distance;
                nearest = band;
            }
        }

        return nearest;
    }
}
