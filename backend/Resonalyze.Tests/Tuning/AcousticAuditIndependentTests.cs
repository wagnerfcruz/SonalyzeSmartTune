using System.Numerics;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Fingerprint;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Verification;
using Xunit;

namespace Resonalyze.Tests.Tuning;

public sealed class AcousticAuditIndependentTests
{
    [Theory]
    [InlineData(0, 512)]
    [InlineData(100, 612)]
    [InlineData(600, 88)]
    public void M08_ReflectionsMatchExactTransferBetweenBins(int peak, int echo)
    {
        var samples = new double[1024];
        samples[peak] = 1;
        samples[echo] = 0.8;
        double[] grid = [20, 70.3125, 1003.17, 23999];
        var measured = TransferReader.Read(samples, 48000, grid);
        for (int i = 0; i < grid.Length; i++)
        {
            Complex At(int n) => Complex.Exp(-Complex.ImaginaryOne * Math.Tau * grid[i] * n / 48000);
            // The record is circular and the reader folds it at its own middle, exactly as DspMath.ToSignedLag
            // reads it everywhere else in the engine: a sample past N/2 is the negative lag it wraps to. The
            // fold's boundary is the record's, never the peak's, so the reading stays linear in the signal.
            int Signed(int n) => n <= 1024 / 2 ? n : n - 1024;
            Complex expected = At(Signed(peak)) + 0.8 * At(Signed(echo));
            Assert.InRange((measured.Values[i]!.Value - expected).Magnitude, 0, 1e-10);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void M09_ReferenceIndependentLawsAgreeOnBothSidesOfCapture(bool fixedReference)
    {
        IPhaseRotationLaw law = fixedReference ? new FixedReferenceLaw(1, 1, 80) : ConstantLaw.Instance;
        var chain = new ChannelChain(RotationDegrees: 90);
        var declared = new DeclaredChain(RotationDegrees: 90);
        var predicted = ChainSimulator.ResponseAt(80, chain, 48000, law);
        var applied = ChainDeembedder.ChainResponse([80], declared, 48000, rotationLaw: law);
        Assert.InRange((predicted + Complex.ImaginaryOne).Magnitude, 0, 1e-9);
        Assert.InRange((applied[0] - predicted).Magnitude, 0, 1e-9);
    }

    [Fact]
    public void M09_ImpossibleDeclaredAngleIsRejected()
    {
        var chain = new DeclaredChain(RotationDegrees: 180, RotationReferenceHz: 80);
        Assert.Throws<ArgumentException>(() => ChainDeembedder.ChainResponse(
            [80], chain, 48000, rotationLaw: new AllPassAtReferenceLaw(1, 1)));
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(1e-3, 0)]
    [InlineData(1e-6, 0)]
    [InlineData(1e-9, 0)]
    [InlineData(1, 1)]
    [InlineData(1, 5)]
    public void M14M15_PhaseSlopeUsesResolvedBandsRegardlessOfScale(double amplitude, int firstBandSize)
    {
        int[] bins = firstBandSize == 0 ? Enumerable.Range(100, 8).ToArray()
            : Enumerable.Range(500 - firstBandSize / 2, firstBandSize).Concat(Enumerable.Range(997, 7)).ToArray();
        var lower = new Complex[48000];
        var upper = new Complex[48000];
        foreach (int bin in bins)
        {
            lower[bin] = Complex.FromPolarCoordinates(amplitude, -Math.Tau * bin * 0.002);
            upper[bin] = amplitude;
        }
        var result = JunctionPhaseAlignment.AnalyzeWindowedSpectra(
            lower, upper, 48000, firstBandSize == 0 ? 104 : 500, 90, 1010);
        Assert.NotNull(result);
        Assert.Equal(2, result.FitDelayMs, 6);
    }

    [Fact]
    public void M16_SymmetricTapersAreMirroredEvenWhenShort()
    {
        Assert.Equal(new double[] { 0, 1, 1, 1, 0 }, Windowing.TukeyWindow(5, 0.2, 0.2));
        for (int n = 0; n <= 1024; n++)
        {
            foreach (double fade in new[] { 0, 0.2, 0.5, 1.0 })
            {
                var w = Windowing.TukeyWindow(n, fade, fade);
                for (int i = 0; i < n / 2; i++)
                    Assert.Equal(w[i], w[n - 1 - i], 12);
            }
        }
    }
}
