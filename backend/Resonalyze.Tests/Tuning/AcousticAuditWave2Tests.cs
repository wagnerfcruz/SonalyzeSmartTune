using System.Numerics;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Verification;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Regression tests for Wave 2 of the acoustic engine audit:
/// M03 (JunctionReader 1/6-octave vector averaging removes bulk delay ramp before averaging and restores exact phase),
/// M08 (TransferReader removes bulk arrival delay before FFT bin interpolation and restores continuous propagation phase),
/// M14 (JunctionPhaseAlignment skips non-finite bins, unwraps continuously across gaps, and centers weighted linear fit),
/// M15 (JunctionPhaseAlignment refines both normal and inverted optima symmetrically before deciding BestInvert),
/// M16 (Windowing validates negative/non-finite inputs and scales TukeyWindowHalfZeroPadded on the active half).
/// </summary>
public sealed class AcousticAuditWave2Tests
{
    // =========================================================================
    // M03 — JunctionReader preserves magnitude and phase under pure delay
    // =========================================================================

    [Fact]
    public void M03_JunctionReaderPreservesUnityMagnitudeAndExactPhaseForDelayedImpulseAbove1kHz()
    {
        const int rate = 48_000;
        const double delayMs = 5.0; // 240 samples -> over 1/6-oct at 3 kHz (~347 Hz), raw phase wraps ~1.73 cycles!
        int peak = (int)Math.Round(delayMs * rate / 1000.0);
        var ir = new Complex[8192];
        ir[peak] = Complex.One;

        PointSpectrum spec = JunctionReader.Read(ir, rate, JunctionClass.MidTweeter);

        // At 3 kHz, old un-derotated averaging suffered ~-17 dB sinc attenuation and 180° phase flip.
        int tested = 0;
        for (int i = 0; i < spec.Count; i++)
        {
            double hz = spec.FrequenciesHz[i];
            if (hz < 1_000.0 || hz > 12_000.0 || spec.Values[i] is not { } value)
            {
                continue;
            }

            double magDb = 20.0 * Math.Log10(value.Magnitude);
            Assert.InRange(magDb, -0.05, 0.05);

            Complex expected = Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * (peak / (double)rate));
            double phaseErrRad = Math.Abs((value * Complex.Conjugate(expected)).Phase);
            Assert.InRange(phaseErrRad, 0.0, 1e-3);
            tested++;
        }

        Assert.True(tested > 50);
    }

    [Fact]
    public void M03_JunctionReaderAveragePreservesDelayedTransferFunction()
    {
        const int rate = 48_000;
        const double delaySeconds = 0.004; // 4 ms
        double[] freqs = JunctionReader.GridOf(JunctionClass.MidTweeter);
        var values = new Complex[freqs.Length];
        for (int i = 0; i < freqs.Length; i++)
        {
            values[i] = Complex.FromPolarCoordinates(1.0, -Math.Tau * freqs[i] * delaySeconds);
        }

        PointSpectrum averaged = JunctionReader.Average(freqs, values, JunctionClass.MidTweeter, rate);

        for (int i = 0; i < averaged.Count; i++)
        {
            double hz = averaged.FrequenciesHz[i];
            if (hz < 1_000.0 || hz > 15_000.0 || averaged.Values[i] is not { } v)
            {
                continue;
            }

            Assert.InRange(20.0 * Math.Log10(v.Magnitude), -0.05, 0.05);
            Complex expected = Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * delaySeconds);
            Assert.InRange(Math.Abs((v * Complex.Conjugate(expected)).Phase), 0.0, 1e-3);
        }
    }

    // =========================================================================
    // M08 — TransferReader preserves magnitude and phase for long delays
    // =========================================================================

    [Fact]
    public void M08_TransferReaderPreservesUnityMagnitudeAndExactPhaseAtHalfBinOffsetFor20msDelay()
    {
        const int rate = 48_000;
        const int length = 4096;
        const int peakSample = 960; // 20.0 ms -> Δφ/bin = 2π * 11.71875 * 0.020 ≈ 84° (chord loss -2.58 dB without derotation!)
        var impulse = new double[length];
        impulse[peakSample] = 1.0;

        // Evaluate strictly at half-bin frequencies where linear Cartesian interpolation error is worst.
        double binWidth = (double)rate / length;
        double[] probeFreqs = { 10.5 * binWidth, 50.5 * binWidth, 250.5 * binWidth, 1000.5 * binWidth };

        PointSpectrum spec = TransferReader.Read(impulse, rate, probeFreqs);

        for (int i = 0; i < probeFreqs.Length; i++)
        {
            Complex actual = spec.Values[i]!.Value;
            double magDb = 20.0 * Math.Log10(actual.Magnitude);
            Assert.InRange(magDb, -0.01, 0.01);

            Complex expected = Complex.FromPolarCoordinates(1.0, -Math.Tau * probeFreqs[i] * (peakSample / (double)rate));
            double phaseErrRad = Math.Abs((actual * Complex.Conjugate(expected)).Phase);
            Assert.InRange(phaseErrRad, 0.0, 1e-4);
        }
    }

    // =========================================================================
    // M14 & M15 — JunctionPhaseAlignment numerical stability & symmetric refinement
    // =========================================================================

    [Fact]
    public void M14_JunctionPhaseAlignmentToleratesNonFiniteBinsAndRecoversHighFrequencyFitDelay()
    {
        const int rate = 48_000;
        int n = JunctionPhaseAlignment.AnalysisLengthFor(rate);
        double binWidth = (double)rate / n;
        const double trueDelayMs = 0.35; // lower arrives 0.35 ms later than upper

        var lower = new Complex[n];
        var upper = new Complex[n];
        for (int i = 1; i < n / 2; i++)
        {
            double hz = i * binWidth;
            upper[i] = Complex.One;
            lower[i] = Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * trueDelayMs / 1000.0);
        }

        // Inject a NaN bin inside the analysis band; it must be skipped rather than aborting the whole analysis.
        int nanBin = (int)Math.Round(3000.0 / binWidth);
        lower[nanBin] = new Complex(double.NaN, 0.0);

        JunctionPhaseResult? result = JunctionPhaseAlignment.AnalyzeSpectra(
            lower, upper, rate, crossoverHz: 3000.0, bandLowHz: 2000.0, bandHighHz: 4500.0);

        Assert.NotNull(result);
        Assert.InRange(result!.FitDelayMs, trueDelayMs - 0.02, trueDelayMs + 0.02);
        Assert.InRange(result.BestScore, 0.99, 1.0001);
        Assert.False(result.BestInvert);
    }

    [Fact]
    public void M15_JunctionPhaseAlignmentRefinesBothNormalAndInvertedScoresSymmetrically()
    {
        const int rate = 48_000;
        int n = JunctionPhaseAlignment.AnalysisLengthFor(rate);
        double binWidth = (double)rate / n;
        // Exact half-step off-grid delay with inverted polarity.
        const double crossoverHz = 100.0;
        const double delayMs = 0.0390625; // half of 10 ms / 128

        var lower = new Complex[n];
        var upper = new Complex[n];
        for (int i = 1; i < n / 2; i++)
        {
            double hz = i * binWidth;
            upper[i] = Complex.One;
            lower[i] = -Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * delayMs / 1000.0);
        }

        JunctionPhaseResult? result = JunctionPhaseAlignment.AnalyzeSpectra(
            lower, upper, rate, crossoverHz: crossoverHz, bandLowHz: 60.0, bandHighHz: 160.0);

        Assert.NotNull(result);
        Assert.True(result!.BestInvert);
        Assert.InRange(result.BestScore, 0.999, 1.0001);
        Assert.True(double.IsFinite(result.OppositePolarityScore));
        Assert.True(result.BestScore > result.OppositePolarityScore + JunctionPhaseAlignment.PolarityFlipAdvantage);
    }

    // =========================================================================
    // M16 — Windowing bounds and half-zero-padded Tukey fade length
    // =========================================================================

    [Fact]
    public void M16_WindowingRejectsInvalidInputsAndScalesHalfZeroPaddedFadeOnActiveHalf()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Windowing.TukeyWindow(-1, 0.2, 0.2));
        Assert.Throws<ArgumentOutOfRangeException>(() => Windowing.TukeyWindow(16, double.NaN, 0.2));
        Assert.Throws<ArgumentOutOfRangeException>(() => Windowing.TukeyWindowHalfZeroPadded(-1, 0.2, 0.2));
        Assert.Throws<ArgumentOutOfRangeException>(() => Windowing.TukeyWindowHalfZeroPadded(16, 0.2, double.PositiveInfinity));

        // Length 1 must return [1.0], not [0.0].
        Assert.Equal(new[] { 1.0 }, Windowing.TukeyWindowHalfZeroPadded(1, 0.2, 0.2));

        // For window = 100 (active half = 50) with left=0.4, right=0.4:
        // Active half fade samples = Round(0.4 * 49 * 0.5) = 10 on each side -> flat top of 30 samples (1.0) in [10..39].
        // Previously it passed window=100, giving 20 fade samples on each side (only 10 flat samples!).
        double[] w = Windowing.TukeyWindowHalfZeroPadded(100, 0.4, 0.4);
        int flatCount = 0;
        for (int i = 0; i < 50; i++)
        {
            if (Math.Abs(w[i] - 1.0) < 1e-12)
            {
                flatCount++;
            }
        }

        Assert.InRange(flatCount, 28, 32);
        for (int i = 50; i < 100; i++)
        {
            Assert.Equal(0.0, w[i]);
        }
    }
}
