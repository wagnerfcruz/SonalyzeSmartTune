using FsCheck;

namespace Resonalyze.Tests.Generators;

public sealed record RewImportCase(
    int SampleRate, int PeakIndex, double ArrivalSamples, double PulseWidth, double Amplitude, bool Normalised)
{
    internal string Write() => RewImpulseTextWriter.Write(
        RewImpulseTextWriter.GaussianImpulse(512, PeakIndex, PulseWidth, Amplitude),
        SampleRate, (ArrivalSamples - PeakIndex) / SampleRate, PeakIndex,
        Normalised ? Math.Abs(Amplitude) : null);
}

public static class RewImportGenerators
{
    public static Arbitrary<RewImportCase> RewCases() => Arb.From(
        from rate in Gen.Elements(44_100, 48_000, 96_000)
        from peak in Gen.Choose(128, 190)
        from whole in Gen.Choose(4, 70)
        from fraction in Gen.Choose(1, 999)
        from width in Gen.Choose(2, 8)
        from amplitude in Gen.Elements(-0.73, -0.12, 0.25, 0.83)
        from normalised in Arb.Generate<bool>()
        select new RewImportCase(rate, peak, whole + fraction / 1000.0, width, amplitude, normalised));
}
