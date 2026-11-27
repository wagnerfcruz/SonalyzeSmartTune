using System.Numerics;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;

namespace Resonalyze.Tests.Generators;

/// <summary>
/// Synthetic junction plants (Req. 26.1, 13.1): a subwoofer and a midbass whose responses are given analytically on the
/// class's decision grid — a delay carried as e^(−j2πfτ) and a crossover as <see cref="CrossoverFilter.Response"/> — so a
/// test can place a known junction and assert on what the metrics recover, without an FFT or an impulse.
/// </summary>
public static class SyntheticJunction
{
    public const int ProcessorRate = 192_000;

    /// <summary>The device profile the solver runs in: the STEG's 0.01 ms grid.</summary>
    public static DeviceProfile Profile => DeviceProfile.FromPreset("steg-ss-dsp12");

    /// <summary>A plant that is a high-pass of <paramref name="hpHz"/> and a delay of <paramref name="delayMs"/>.</summary>
    public static PointSpectrum HighPassPlant(
        JunctionClass junction,
        double hpHz,
        double delayMs,
        int slope = 24,
        CrossoverFilterFamily family = CrossoverFilterFamily.LinkwitzRiley,
        double gainDb = 0.0)
    {
        var spec = new CrossoverSpec(
            CrossoverKind.HighPass,
            HighPassEdge: new CrossoverEdge(family, hpHz, slope));
        return PlantOn(junction, hz => CrossoverFilter.Response(spec, hz, ProcessorRate) *
            Math.Pow(10.0, gainDb / 20.0) *
            Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * delayMs / 1000.0));
    }

    /// <summary>A plant that is a low-pass of <paramref name="lpHz"/> and a delay of <paramref name="delayMs"/>.</summary>
    public static PointSpectrum LowPassPlant(
        JunctionClass junction,
        double lpHz,
        double delayMs,
        int slope = 24,
        CrossoverFilterFamily family = CrossoverFilterFamily.LinkwitzRiley,
        double gainDb = 0.0)
    {
        var spec = new CrossoverSpec(
            CrossoverKind.LowPass,
            LowPassEdge: new CrossoverEdge(family, lpHz, slope));
        return PlantOn(junction, hz => CrossoverFilter.Response(spec, hz, ProcessorRate) *
            Math.Pow(10.0, gainDb / 20.0) *
            Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * delayMs / 1000.0));
    }

    /// <summary>A plant that is a band-pass and a delay: a way that already has both of its crossover edges.</summary>
    public static PointSpectrum BandPassPlant(
        JunctionClass junction, double hpHz, double lpHz, double delayMs, int slope = 24)
    {
        var spec = new CrossoverSpec(
            CrossoverKind.BandPass,
            LowPassEdge: new CrossoverEdge(CrossoverFilterFamily.LinkwitzRiley, lpHz, slope),
            HighPassEdge: new CrossoverEdge(CrossoverFilterFamily.LinkwitzRiley, hpHz, slope));
        return PlantOn(junction, hz => CrossoverFilter.Response(spec, hz, ProcessorRate) *
            Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * delayMs / 1000.0));
    }

    /// <summary>A plant whose response is a flat delay, for the cases that only care about the arrival.</summary>
    public static PointSpectrum FlatPlant(JunctionClass junction, double delayMs, double gainDb = 0.0) =>
        PlantOn(junction, hz => Math.Pow(10.0, gainDb / 20.0) *
            Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * delayMs / 1000.0));

    /// <summary>The junction at one point: the sub's plant and the midbass's plant.</summary>
    public static JunctionPoint Point(
        string pointId,
        JunctionClass junction,
        double subLpHz,
        double subDelayMs,
        double midHpHz,
        double midDelayMs,
        double subGainDb = 0.0,
        double midGainDb = 0.0)
    {
        WayPlant sub = new(
            pointId, subDelayMs, LowPassPlant(junction, subLpHz, subDelayMs, gainDb: subGainDb));
        WayPlant mid = new(
            pointId, midDelayMs, HighPassPlant(junction, midHpHz, midDelayMs, gainDb: midGainDb));
        return new JunctionPoint(pointId, sub, mid);
    }

    /// <summary>A request with one sub↔midbass junction of the given crossovers, at a few points per side.</summary>
    public static SubSolveRequest Request(
        double subLpHz,
        double midHpHz,
        int pointsPerSide = 2,
        double subDelayMs = 0.0,
        double midDelayMs = 0.0,
        double subGainDb = 0.0,
        double midGainDb = 0.0,
        TapePrior? tape = null,
        ArrivalReading? arrival = null)
    {
        JunctionClass junction = JunctionClass.Bass;
        var left = new List<JunctionPoint>(pointsPerSide);
        var right = new List<JunctionPoint>(pointsPerSide);
        for (int i = 0; i < pointsPerSide; i++)
        {
            left.Add(Point($"p{i + 1}", junction, subLpHz, subDelayMs, midHpHz, midDelayMs, subGainDb, midGainDb));
            right.Add(Point($"p{i + 6}", junction, subLpHz, subDelayMs, midHpHz, midDelayMs, subGainDb, midGainDb));
        }

        return new SubSolveRequest(
            Left: new JunctionSide(Array.AsReadOnly(left.ToArray())),
            Right: new JunctionSide(Array.AsReadOnly(right.ToArray())),
            // The plants already carry the crossover the ways run (they are the low-pass and the high-pass themselves),
            // so the candidate only dials its level and delay: applying the same crossover again would filter twice.
            Filters: new SubFilters(
                SubHighPass: null,
                SubLowPass: null,
                MidbassHighPass: null,
                MidbassLowPass: null,
                SubLevelHighDb: 12.0),
            Profile: Profile,
            Front: new FrontBlock(LargestInternalDelayMs: 0.0),
            JunctionClass: junction,
            Tape: tape,
            SubArrival: arrival);
    }

    /// <summary>A plant multiplied by a factor, for a test that needs a notch or a tilt on top of a way's shape.</summary>
    public static PointSpectrum Multiply(PointSpectrum spectrum, Func<double, Complex> factor)
    {
        ArgumentNullException.ThrowIfNull(spectrum);
        ArgumentNullException.ThrowIfNull(factor);
        var values = new Complex?[spectrum.Count];
        for (int i = 0; i < spectrum.Count; i++)
        {
            values[i] = spectrum.Values[i] is { } value ? value * factor(spectrum.FrequenciesHz[i]) : null;
        }

        return new PointSpectrum(spectrum.FrequenciesHz, Array.AsReadOnly(values), spectrum.SampleRateHz);
    }

    private static PointSpectrum PlantOn(JunctionClass junction, Func<double, Complex> response)
    {
        double[] grid = JunctionReader.GridOf(junction);
        var values = new Complex?[grid.Length];
        for (int i = 0; i < grid.Length; i++)
        {
            values[i] = response(grid[i]);
        }

        return new PointSpectrum(Array.AsReadOnly(grid), Array.AsReadOnly(values), ProcessorRate);
    }
}
