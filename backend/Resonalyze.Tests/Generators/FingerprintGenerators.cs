using FsCheck;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Fingerprint;
using Resonalyze.Tuning.Profiles;

namespace Resonalyze.Tests.Generators;

/// <summary>One synthetic filter of the device's grid, with the family, slope and corner the property has to recover.</summary>
/// <param name="Family">The family dialled.</param>
/// <param name="SlopeDbPerOctave">The slope dialled.</param>
/// <param name="FrequencyHz">The corner dialled, between 200 Hz and 5 kHz.</param>
/// <param name="HighPass">Which edge the filter is.</param>
public sealed record SyntheticFilterCase(
    CrossoverFilterFamily Family,
    int SlopeDbPerOctave,
    double FrequencyHz,
    bool HighPass)
{
    public FilterSetting Setting => new(Family, SlopeDbPerOctave, FrequencyHz);

    public FingerprintFilterEdge Edge => HighPass ? FingerprintFilterEdge.HighPass : FingerprintFilterEdge.LowPass;

    public override string ToString() =>
        $"{Family} {SlopeDbPerOctave} dB/oct {(HighPass ? "HP" : "LP")} at {FrequencyHz:0.##} Hz";
}

/// <summary>One synthetic rotation law, with the kind, order, Q and reference the property has to recover.</summary>
/// <param name="Kind">Which family of law.</param>
/// <param name="Order">The all-pass order.</param>
/// <param name="Q">The Q the unit uses for a second-order law.</param>
/// <param name="FixedReferenceHz">The fixed reference, for <see cref="RotationLawKind.FixedReference"/>.</param>
public sealed record SyntheticRotationCase(
    RotationLawKind Kind,
    int Order,
    double Q,
    double FixedReferenceHz)
{
    /// <summary>The law as the unit really runs it.</summary>
    public IPhaseRotationLaw Law => Kind switch
    {
        RotationLawKind.Constant => ConstantLaw.Instance,
        RotationLawKind.FixedReference => new FixedReferenceLaw(Order, Q, FixedReferenceHz),
        _ => new AllPassAtReferenceLaw(Order, Q)
    };

    public override string ToString() => $"{Kind} order {Order} Q {Q:0.##} at {FixedReferenceHz:0} Hz";
}

/// <summary>One synthetic all-pass, with the order, Q and corner scope the property has to recover.</summary>
public sealed record SyntheticAllPassCase(int Order, double Q, double FrequencyHz, double CornerScale)
{
    public override string ToString() =>
        $"AP{Order} Q {Q:0.##} at {FrequencyHz:0} Hz scaled {CornerScale:0.####}";
}

/// <summary>
/// Generators of Property 21 and Property 22 (Req. 12.2–12.4, 12.8, 12.9, 12.7, 14.10, 22.6): filters of the device's
/// grid across the corner range the design names, rotation laws of every family the sheet models, dialled all-passes, and
/// profile states with each law verified or not.
/// </summary>
public static class FingerprintGenerators
{
    /// <summary>The corners the design's Property 21 names: 200 Hz to 5 kHz.</summary>
    public const double LowestCornerHz = 200.0;
    public const double HighestCornerHz = 5_000.0;

    /// <summary>The slopes each family offers, as the STEG's grid states them.</summary>
    private static readonly Gen<(CrossoverFilterFamily Family, int Slope)> FamilySlope =
        Gen.Elements(
            (CrossoverFilterFamily.Butterworth, 12), (CrossoverFilterFamily.Butterworth, 24),
            (CrossoverFilterFamily.Butterworth, 48),
            (CrossoverFilterFamily.LinkwitzRiley, 12), (CrossoverFilterFamily.LinkwitzRiley, 24),
            (CrossoverFilterFamily.LinkwitzRiley, 48),
            (CrossoverFilterFamily.Bessel, 12), (CrossoverFilterFamily.Bessel, 24),
            (CrossoverFilterFamily.Bessel, 48));

    public static Arbitrary<SyntheticFilterCase> Filters() =>
        Arb.From(
            from entry in FamilySlope
            from ratio in Gen.Choose(0, 1000)
            from highPass in Arb.Generate<bool>()
            select new SyntheticFilterCase(
                entry.Family,
                entry.Slope,
                Math.Round(LowestCornerHz * Math.Pow(HighestCornerHz / LowestCornerHz, ratio / 1000.0), 3),
                highPass));

    public static Arbitrary<SyntheticRotationCase> Rotations() =>
        Arb.From(
            // Property 21 names the family of laws a device realizes with an all-pass (Req. 12.3, 12.8); a constant angle
            // is not one of them, so the generator stays inside what the design's property covers.
            from kind in Gen.Elements(
                RotationLawKind.AllPassAtReference, RotationLawKind.AllPassAtReference,
                RotationLawKind.FixedReference)
            from order in Gen.Elements(1, 2)
            from qNumerator in Gen.Choose(10, 40)      // 0.5 … 2.0, the Q range the property names.
            from reference in Gen.Choose(500, 2000)
            select new SyntheticRotationCase(kind, order, Math.Round(qNumerator / 20.0, 3), reference));

    public static Arbitrary<SyntheticAllPassCase> AllPasses() =>
        Arb.From(
            from order in Gen.Elements(1, 2)
            from qNumerator in Gen.Choose(10, 40)
            from corner in Gen.Choose(500, 2000)
            from scale in Gen.Choose(0, 3)
            select new SyntheticAllPassCase(
                order,
                Math.Round(qNumerator / 20.0, 3),
                corner,
                Math.Round(1.0 + scale * 0.01, 3)));
}
