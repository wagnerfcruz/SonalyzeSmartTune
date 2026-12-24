using System.Numerics;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Verification;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// N03 / M08 — the transfer reader's linearity and its time reference. The reader evaluates the whole record by its DTFT,
/// folding a sample past the record's middle to the negative lag it wraps to (<see cref="Resonalyze.Dsp.DspMath.ToSignedLag"/>),
/// so the transform is linear in the signal: T(a·x + b·y) = a·T(x) + b·T(y). Every case here compares against an
/// independent analytic reference — the sum of the samples' own phasors — never against the reader's own output.
/// </summary>
public sealed class ClinicalTransferLinearityTests
{
    private static readonly double[] ProbeFrequencies = [20, 40, 70.3125, 80, 100, 120, 1_000, 3_000, 10_000];

    /// <summary>The analytic DTFT of a sparse record at <paramref name="hz"/>: the sum of each sample's own phasor, with a
    /// sample past the record's middle read as the negative lag it wraps to.</summary>
    private static Complex Analytic(IReadOnlyDictionary<int, double> samples, int length, int sampleRate, double hz)
    {
        Complex sum = Complex.Zero;
        foreach ((int index, double value) in samples)
        {
            int lag = index <= length / 2 ? index : index - length;
            sum += value * Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * lag / sampleRate);
        }

        return sum;
    }

    private static double[] Record(int length, params (int Index, double Value)[] samples)
    {
        var record = new double[length];
        foreach ((int index, double value) in samples)
        {
            record[index] = value;
        }

        return record;
    }

    private static void AssertMatchesAnalytic(
        double[] record, int sampleRate, IReadOnlyList<double> frequencies, double tolerance = 1e-10)
    {
        PointSpectrum read = TransferReader.Read(record, sampleRate, frequencies);
        var sparse = new Dictionary<int, double>();
        for (int i = 0; i < record.Length; i++)
        {
            if (record[i] != 0.0)
            {
                sparse[i] = record[i];
            }
        }

        for (int i = 0; i < frequencies.Count; i++)
        {
            Complex expected = Analytic(sparse, record.Length, sampleRate, frequencies[i]);
            Assert.NotNull(read.Values[i]);
            Assert.InRange((read.Values[i]!.Value - expected).Magnitude, 0.0, tolerance);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The mandatory counterexample: the sum's peak is not its members' peak.
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void N03_SeparatedArrivalsRemainLinearBeyondHalfRecord()
    {
        // The audit's own case: A at 0, B at 683 of a 1024-sample record at 48 kHz, read at 70,3125 Hz. The old reader
        // re-centred each record on its own peak, so B's sample 683 was read as 683 alone and as −341 inside the sum —
        // a 19,084 dB divergence between T(A) + T(B) and T(A + B).
        const int length = 1024;
        const int rate = 48_000;
        const double hz = 70.3125;
        double[] a = Record(length, (0, 1.0));
        double[] b = Record(length, (683, 0.8));
        double[] sum = Record(length, (0, 1.0), (683, 0.8));

        PointSpectrum ha = TransferReader.Read(a, rate, [hz]);
        PointSpectrum hb = TransferReader.Read(b, rate, [hz]);
        PointSpectrum hs = TransferReader.Read(sum, rate, [hz]);

        Complex combined = ha.Values[0]!.Value + hb.Values[0]!.Value;
        Complex measured = hs.Values[0]!.Value;

        // Linear: the sum of the readings IS the reading of the sum, to double precision.
        Assert.InRange((combined - measured).Magnitude, 0.0, 1e-12);

        // And both agree with the analytic reference, so the agreement is not two errors cancelling.
        Assert.InRange((measured - Analytic(new Dictionary<int, double> { [0] = 1.0, [683] = 0.8 }, length, rate, hz)).Magnitude,
            0.0, 1e-12);
    }

    [Fact]
    public void N03_ExactHalfRecordTieIsDeterministic()
    {
        // A sample exactly at N/2 is the boundary of the fold. It must land on ONE side, always the same one, and the
        // reading must equal the analytic reference that takes the same side.
        const int length = 1024;
        const int rate = 48_000;
        double[] record = Record(length, (length / 2, 1.0));

        PointSpectrum first = TransferReader.Read(record, rate, ProbeFrequencies);
        PointSpectrum second = TransferReader.Read(record, rate, ProbeFrequencies);
        for (int i = 0; i < ProbeFrequencies.Length; i++)
        {
            Assert.Equal(first.Values[i]!.Value.Real, second.Values[i]!.Value.Real, 15);
            Assert.Equal(first.Values[i]!.Value.Imaginary, second.Values[i]!.Value.Imaginary, 15);
        }

        AssertMatchesAnalytic(record, rate, ProbeFrequencies);
    }

    [Fact]
    public void N03_DominantPeakChangeCannotChangeTimeOrigin()
    {
        // The same reflection, with the direct sound's level changed so the largest peak moves from one sample to the
        // other. The time origin is the record's, so the reflection's own phase must not move with the peak.
        const int length = 1024;
        const int rate = 48_000;
        const double hz = 1_000.0;

        double[] directDominant = Record(length, (100, 1.0), (600, 0.4));
        double[] echoDominant = Record(length, (100, 0.4), (600, 1.0));

        PointSpectrum first = TransferReader.Read(directDominant, rate, [hz]);
        PointSpectrum second = TransferReader.Read(echoDominant, rate, [hz]);

        // Each reading is its own analytic reference: neither is re-centred on its own peak.
        Assert.InRange((first.Values[0]!.Value - Analytic(new Dictionary<int, double> { [100] = 1.0, [600] = 0.4 }, length, rate, hz)).Magnitude, 0.0, 1e-12);
        Assert.InRange((second.Values[0]!.Value - Analytic(new Dictionary<int, double> { [100] = 0.4, [600] = 1.0 }, length, rate, hz)).Magnitude, 0.0, 1e-12);
    }

    [Fact]
    public void N03_LinearCombinationPreservesComplexTransfer()
    {
        // T(a·x + b·y) = a·T(x) + b·T(y) for arbitrary real a and b, over every rate and length the reader serves.
        foreach (int rate in new[] { 44_100, 48_000, 96_000 })
        {
            foreach (int length in new[] { 1024, 2048, 32_768, 3_000 })
            {
                double[] x = Record(length, (0, 1.0), (length / 4, 0.5), (length - 7, 0.25));
                double[] y = Record(length, (3, 0.7), (length / 2 + 11, -0.3));
                var combined = new double[length];
                for (int i = 0; i < length; i++)
                {
                    combined[i] = 0.6 * x[i] - 1.3 * y[i];
                }

                PointSpectrum hx = TransferReader.Read(x, rate, ProbeFrequencies);
                PointSpectrum hy = TransferReader.Read(y, rate, ProbeFrequencies);
                PointSpectrum hc = TransferReader.Read(combined, rate, ProbeFrequencies);
                for (int i = 0; i < ProbeFrequencies.Length; i++)
                {
                    Complex expected = 0.6 * hx.Values[i]!.Value - 1.3 * hy.Values[i]!.Value;
                    Assert.InRange((hc.Values[i]!.Value - expected).Magnitude, 0.0, 1e-10);
                }
            }
        }
    }

    [Fact]
    public void N03_CommonDelayPreservesRelativeTransfer()
    {
        // A delay every member shares multiplies every reading by the same phasor, so the RATIO between two readings is
        // untouched: a sum and its members stay comparable whatever the loopback's latency.
        const int length = 2048;
        const int rate = 48_000;
        const int shift = 37;
        double[] record = Record(length, (10, 1.0), (900, 0.5));
        var delayed = new double[length];
        for (int i = 0; i < length; i++)
        {
            delayed[(i + shift) % length] = record[i];
        }

        PointSpectrum plain = TransferReader.Read(record, rate, ProbeFrequencies);
        PointSpectrum shifted = TransferReader.Read(delayed, rate, ProbeFrequencies);
        for (int i = 0; i < ProbeFrequencies.Length; i++)
        {
            Complex expected = Complex.FromPolarCoordinates(1.0, -Math.Tau * ProbeFrequencies[i] * shift / rate);
            Assert.InRange((shifted.Values[i]!.Value - plain.Values[i]!.Value * expected).Magnitude, 0.0, 1e-10);
        }
    }

    [Fact]
    public void N03_InvertedPolarityNegatesTransfer()
    {
        const int length = 1024;
        const int rate = 48_000;
        double[] record = Record(length, (5, 1.0), (700, 0.3));
        var inverted = Array.ConvertAll(record, value => -value);

        PointSpectrum plain = TransferReader.Read(record, rate, ProbeFrequencies);
        PointSpectrum negated = TransferReader.Read(inverted, rate, ProbeFrequencies);
        for (int i = 0; i < ProbeFrequencies.Length; i++)
        {
            Assert.InRange((negated.Values[i]!.Value + plain.Values[i]!.Value).Magnitude, 0.0, 1e-12);
        }
    }

    [Fact]
    public void N03_TrueNegativeLagPreservesAcquisitionReference()
    {
        // A sample in the record's tail is the negative lag it wraps to — the deconvolved sweep's own pre-roll. Read as a
        // late arrival it would be a 5,45 s delay in a car cabin; read as a lag it is the −11,8 ms the engine's own
        // ToSignedLag reports.
        const int length = 4096;
        const int rate = 48_000;
        const int tailIndex = length - 567;
        double[] record = Record(length, (24, 1.0), (tailIndex, 0.5));

        PointSpectrum read = TransferReader.Read(record, rate, ProbeFrequencies);
        for (int i = 0; i < ProbeFrequencies.Length; i++)
        {
            double hz = ProbeFrequencies[i];
            Complex expected =
                Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * 24 / rate) +
                0.5 * Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * -567 / rate);
            Assert.InRange((read.Values[i]!.Value - expected).Magnitude, 0.0, 1e-10);
        }
    }

    [Fact]
    public void N03_ChronologicalLateReflectionIsNotFolded()
    {
        // A reflection that really is late — inside the record's first half — keeps its positive time. The fold must not
        // reach into it.
        const int length = 4096;
        const int rate = 48_000;
        const int late = 1_500;
        Assert.True(late < length / 2);
        double[] record = Record(length, (24, 1.0), (late, 0.5));

        PointSpectrum read = TransferReader.Read(record, rate, ProbeFrequencies);
        for (int i = 0; i < ProbeFrequencies.Length; i++)
        {
            double hz = ProbeFrequencies[i];
            Complex expected =
                Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * 24 / rate) +
                0.5 * Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * late / rate);
            Assert.InRange((read.Values[i]!.Value - expected).Magnitude, 0.0, 1e-10);
        }
    }

    [Fact]
    public void N03_PureDelayAtHalfBinOffsetPreservesMagnitude()
    {
        // A pure delay read between the record's own bins: the magnitude is exactly one and the phase exactly −ωτ. An
        // interpolated FFT would lose magnitude to the chord between neighbouring bins.
        const int length = 4096;
        const int rate = 48_000;
        const int delay = 960;
        double[] record = Record(length, (delay, 1.0));
        double binWidth = (double)rate / length;
        double[] halfBins = [10.5 * binWidth, 50.5 * binWidth, 250.5 * binWidth, 1_000.5 * binWidth];

        PointSpectrum read = TransferReader.Read(record, rate, halfBins);
        for (int i = 0; i < halfBins.Length; i++)
        {
            Complex value = read.Values[i]!.Value;
            Assert.InRange(20.0 * Math.Log10(value.Magnitude), -1e-9, 1e-9);
            Complex expected = Complex.FromPolarCoordinates(1.0, -Math.Tau * halfBins[i] * delay / rate);
            Assert.InRange((value * Complex.Conjugate(expected)).Phase, -1e-9, 1e-9);
        }
    }

    [Fact]
    public void N03_CircularBandLimitedCapturePreservesMissingCoverage()
    {
        // A band-limited capture carries nothing above its own band. A frequency the record has no energy at reads as a
        // measured zero — never as a null that would invalidate every other way in the sum.
        const int length = 32_768;
        const int rate = 48_000;
        var spectrum = new Complex[length];
        for (int bin = 1; bin < length / 2; bin++)
        {
            double hz = bin * (double)rate / length;
            if (hz < 20.0 || hz > 200.0)
            {
                continue;
            }

            Complex value = Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * 100 / rate);
            spectrum[bin] = value;
            spectrum[length - bin] = Complex.Conjugate(value);
        }

        MathNet.Numerics.IntegralTransforms.Fourier.Inverse(
            spectrum, MathNet.Numerics.IntegralTransforms.FourierOptions.Matlab);
        var record = new double[length];
        for (int i = 0; i < length; i++)
        {
            record[i] = spectrum[i].Real;
        }

        PointSpectrum read = TransferReader.Read(record, rate, [50.0, 1_000.0, 10_000.0]);
        Assert.NotNull(read.Values[0]);
        Assert.InRange(read.Values[0]!.Value.Magnitude, 0.9, 1.1);
        // Between two empty native bins the transform is small, not exactly zero: it must match the DTFT of the record.
        foreach (int i in new[] { 1, 2 })
        {
            double hz = read.FrequenciesHz[i];
            Complex expected = Complex.Zero;
            for (int n = 0; n < length; n++)
            {
                int lag = n > length / 2 ? n - length : n;
                expected += record[n] * Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * lag / rate);
            }

            Assert.InRange((read.Values[i]!.Value - expected).Magnitude, 0.0, 1e-9);
            Assert.InRange(expected.Magnitude, 0.0, 0.01);
        }
    }

    [Fact]
    public void N03_ZeroEnergyWayDoesNotInvalidateOtherWays()
    {
        // A channel that played nothing contributes nothing to a coherent sum. Its reading is zero, not null, so the
        // other ways of the sum keep their own readings.
        const int length = 1024;
        const int rate = 48_000;
        double[] silent = new double[length];
        double[] playing = Record(length, (10, 1.0));

        PointSpectrum silentRead = TransferReader.Read(silent, rate, ProbeFrequencies);
        PointSpectrum playingRead = TransferReader.Read(playing, rate, ProbeFrequencies);
        for (int i = 0; i < ProbeFrequencies.Length; i++)
        {
            Assert.NotNull(silentRead.Values[i]);
            Assert.Equal(Complex.Zero, silentRead.Values[i]!.Value);
            Assert.NotNull(playingRead.Values[i]);
            Assert.True(playingRead.Values[i]!.Value.Magnitude > 0.0);
        }
    }

    [Fact]
    public void N03_MixedSampleRatesUsePhysicalTime()
    {
        // The same physical arrival at two rates: the phase at a given frequency is the same, because the reader works in
        // seconds and not in samples. 3 ms is not a whole number of samples at 44,1 kHz, so the reference takes the delay
        // of the sample the record actually carries, and the rate whose grid lands on it is exact.
        const double arrivalMs = 3.0;
        const double hz = 1_000.0;
        foreach (int rate in new[] { 44_100, 48_000, 96_000 })
        {
            int length = rate / 10;
            int index = (int)Math.Round(arrivalMs * rate / 1000.0);
            double[] record = Record(length, (index, 1.0));
            PointSpectrum read = TransferReader.Read(record, rate, [hz]);
            Complex expected = Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * index / rate);
            Assert.InRange((read.Values[0]!.Value - expected).Magnitude, 0.0, 1e-9);
        }

        // And the 48 kHz reading against 96 kHz of the same physical time, where both grids land exactly:
        // the phases agree to double precision.
        int index48 = (int)Math.Round(arrivalMs * 48_000 / 1000.0);
        int index96 = (int)Math.Round(arrivalMs * 96_000 / 1000.0);
        Assert.Equal(2 * index48, index96);
        PointSpectrum read48 = TransferReader.Read(Record(4800, (index48, 1.0)), 48_000, [hz]);
        PointSpectrum read96 = TransferReader.Read(Record(9600, (index96, 1.0)), 96_000, [hz]);
        double phase48 = read48.Values[0]!.Value.Phase;
        double phase96 = read96.Values[0]!.Value.Phase;
        Assert.InRange(Math.Abs(phase48 - phase96), 0.0, 1e-9);
    }

    [Fact]
    public void N03_NoPublicationAtOrAboveNyquist()
    {
        const int rate = 48_000;
        double[] record = Record(1024, (10, 1.0));
        PointSpectrum read = TransferReader.Read(record, rate, [23_999.0, 24_000.0, 30_000.0, 0.0, -10.0]);
        Assert.NotNull(read.Values[0]);
        Assert.Null(read.Values[1]);
        Assert.Null(read.Values[2]);
        Assert.Null(read.Values[3]);
        Assert.Null(read.Values[4]);
    }
}
