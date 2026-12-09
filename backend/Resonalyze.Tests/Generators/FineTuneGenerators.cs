using System.Numerics;
using FsCheck;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Finetune;
using Resonalyze.Tuning.Fingerprint;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;

namespace Resonalyze.Tests.Generators;

/// <summary>One generated fine-tune configuration on the STEG's own grid: a front shift, a polarity, a level on the
/// design's −6…+12 dB grid and, when the profile's law is verified, an angle from the law's own list.</summary>
/// <param name="FrontShiftTicks">The front's delay relative to the subwoofer, in ticks.</param>
/// <param name="SubInvert">The subwoofer's polarity.</param>
/// <param name="SubLevelDb">The subwoofer's level relative to the front, in dB.</param>
/// <param name="RotationDegrees">The rotation dialled; null for none.</param>
/// <param name="RotationVerified">The profile's rotation law is verified.</param>
public sealed record FineTuneCase(
    int FrontShiftTicks,
    bool SubInvert,
    double SubLevelDb,
    double? RotationDegrees,
    bool RotationVerified)
{
    /// <summary>The profile the case runs in: the STEG's catalog profile, with its rotation law verified when the case
    /// dials a rotation.</summary>
    public DeviceProfile Profile()
    {
        DeviceProfile profile = SyntheticJunction.Profile;
        if (!RotationVerified)
        {
            return profile;
        }

        var law = new RotationLawFact(
            RotationLawKind.AllPassAtReference, AllPassOrder: 2, Q: 1.0, RotationReference.ChannelCrossover, null);
        return profile.WithFingerprint(
            DeviceFactKeys.RotationLaw, law,
            new FitError(MagnitudeRmsDb: 0.1, MagnitudeMaxDb: 0.2, PhaseRmsDeg: 1.0, PhaseMaxDeg: 2.0));
    }

    public FineTuneConfig Config() => new(FrontShiftTicks, SubInvert, SubLevelDb, RotationDegrees);

    public override string ToString() => string.Create(
        System.Globalization.CultureInfo.InvariantCulture,
        $"shift {FrontShiftTicks} ticks, invert {SubInvert}, level {SubLevelDb} dB, rotation " +
        $"{RotationDegrees?.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) ?? "none"} " +
        $"(law {(RotationVerified ? "verified" : "unverified")})");
}

/// <summary>A generated pair of ways for "align at cursor": the upper way is the lower one delayed by
/// <see cref="TrueDelayMs"/>, inside ±10 ms, both band-limited around a cursor inside both ways' band.</summary>
/// <param name="TrueDelayMs">The delay the upper way really carries, in ms.</param>
/// <param name="CursorHz">The cursor, in Hz.</param>
/// <param name="NoiseDb">A magnitude tilt the two ways share, so the correlation is not of two identical shapes.</param>
/// <param name="SampleRateHz">The rate the pair is sampled at.</param>
public sealed record AlignAtCursorCase(double TrueDelayMs, double CursorHz, double NoiseDb, int SampleRateHz)
{
    /// <summary>The record length, in samples. It is long enough that a one-octave band at the lowest cursor still holds
    /// a dozen FFT bins at 192 kHz, so the correlation reads the delay and not the grid of the transform.</summary>
    public int Length { get; init; } = 65_536;

    /// <summary>The two ways' impulses: a band-pass around the cursor, the upper one delayed by the true delay.</summary>
    public (double[] Lower, double[] Upper) Impulses()
    {
        int length = Length;
        var lower = new Complex[length];
        var upper = new Complex[length];
        double lowHz = Math.Max(20.0, CursorHz / Math.Sqrt(2.0));
        double highHz = Math.Min(SampleRateHz / 2.0 * 0.9, CursorHz * Math.Sqrt(2.0));
        for (int bin = 1; bin <= length / 2; bin++)
        {
            double hz = (double)bin * SampleRateHz / length;
            double weight = hz < lowHz || hz > highHz
                ? 0.0
                : 0.5 - 0.5 * Math.Cos(Math.Tau * (hz - lowHz) / (highHz - lowHz));
            double tilt = Math.Pow(10.0, NoiseDb * Math.Log2(hz / CursorHz) / 20.0);
            // The base arrival sits at 50 ms, far from both ends of the circular record, so a delay inside ±10 ms never
            // wraps and the correlation sees the two ways where they really are.
            Complex value = weight * tilt * Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * 50.0 / 1000.0);
            Complex delayed = value * Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * TrueDelayMs / 1000.0);
            if (bin == length / 2)
            {
                lower[bin] = new Complex(value.Real, 0.0);
                upper[bin] = new Complex(delayed.Real, 0.0);
            }
            else
            {
                lower[bin] = value;
                lower[length - bin] = Complex.Conjugate(value);
                upper[bin] = delayed;
                upper[length - bin] = Complex.Conjugate(delayed);
            }
        }

        MathNet.Numerics.IntegralTransforms.Fourier.Inverse(
            lower, MathNet.Numerics.IntegralTransforms.FourierOptions.Matlab);
        MathNet.Numerics.IntegralTransforms.Fourier.Inverse(
            upper, MathNet.Numerics.IntegralTransforms.FourierOptions.Matlab);
        return (lower.Select(sample => sample.Real).ToArray(), upper.Select(sample => sample.Real).ToArray());
    }

    public override string ToString() => string.Create(
        System.Globalization.CultureInfo.InvariantCulture,
        $"true delay {TrueDelayMs:R} ms, cursor {CursorHz:R} Hz, tilt {NoiseDb:R} dB, {SampleRateHz} Hz");
}

/// <summary>
/// FsCheck generators for the fine-tune tool (Properties 41 and 42). The configurations sit on the STEG's own grid — a
/// 0,01 ms delay step and a 20 ms ceiling, a −6…+12 dB level grid in 2 dB steps, a rotation from the verified law's own
/// angles — and the pairs for "align at cursor" are a known delay inside ±10 ms read at a cursor inside both ways' band.
/// </summary>
public static class FineTuneGenerators
{
    private const int UniformResolution = 1 << 30;

    private static readonly double[] Levels = [-6.0, -4.0, -2.0, 0.0, 2.0, 4.0, 6.0, 8.0, 10.0, 12.0];

    /// <summary>A configuration on the device's grid, with a rotation only when the law is verified and the angle is one
    /// the law realizes at the class's reference frequency.</summary>
    public static Arbitrary<FineTuneCase> Cases() =>
        (from ticks in Gen.Choose(0, SyntheticJunction.Profile.Grid.MaxDelayTicks)
         from invert in Gen.Elements(false, true)
         from level in Gen.Elements(Levels)
         from rotation in Rotations()
         select new FineTuneCase(ticks, invert, level, rotation.Degrees, rotation.Verified))
        .ToArbitrary();

    /// <summary>A pair whose upper way is the lower one delayed by a known τ inside ±10 ms.</summary>
    public static Arbitrary<AlignAtCursorCase> Pairs() =>
        (from delayMs in Uniform(-9.5, 9.5)
         from cursor in Gen.Elements(60.0, 70.0, 80.0, 100.0, 120.0, 250.0, 400.0, 800.0, 1_500.0)
         from tilt in Uniform(-3.0, 3.0)
         from rate in Gen.Elements(48_000, 96_000, 192_000)
         select new AlignAtCursorCase(delayMs, cursor, tilt, rate))
        .ToArbitrary();

    // The angles the verified law offers at the class's reference, or no rotation at all.
    private static Gen<(double? Degrees, bool Verified)> Rotations() =>
        from verified in Gen.Elements(false, true)
        from choice in Gen.Elements(0, 1, 2, 3)
        select verified
            ? (choice switch
            {
                1 => 90.0,
                2 => 180.0,
                3 => 270.0,
                _ => (double?)null
            }, true)
            : ((double?)null, false);

    private static Gen<double> Uniform(double low, double high) =>
        Gen.Choose(0, UniformResolution).Select(n => low + (high - low) * n / UniformResolution);
}