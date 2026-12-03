using FsCheck;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;

namespace Resonalyze.Tests.Generators;

/// <summary>One junction of synthetic plants, with the arrival each side's lower way really has.</summary>
/// <param name="Junction">The class of the junction.</param>
/// <param name="Left">The left side's points.</param>
/// <param name="Right">The right side's points.</param>
/// <param name="ArrivalLeftMs">The left channel's true arrival, in ms.</param>
/// <param name="ArrivalRightMs">The right channel's true arrival, in ms.</param>
public sealed record UpperJunctionCase(
    JunctionClass Junction,
    IReadOnlyList<UpperJunctionPoint> Left,
    IReadOnlyList<UpperJunctionPoint> Right,
    double ArrivalLeftMs,
    double ArrivalRightMs)
{
    /// <summary>The planner's own input for this case.</summary>
    public UpperJunctionInputs ToInputs() =>
        new(Junction, Left, Right);
}

/// <summary>A pair of scores per side, as Property 30 reads them.</summary>
/// <param name="Candidates">The candidate scores.</param>
public sealed record MinimaxCase(IReadOnlyList<SideScores> Candidates);

/// <summary>A crossing inside ONE junction class's window and one of the processor's rates, as Property 31 reads them.
/// <see cref="Junction"/> is the class the corner belongs to, so the test never has to guess or discard a draw.</summary>
public sealed record Lr24Case(JunctionClass Junction, double CrossingHz, int ProcessorSampleRateHz);

/// <summary>A crossing inside the ideal pair's whole physical domain (40 Hz–5 kHz) and one of the processor's rates, as
/// Property 31's second half reads it. No junction class is named because that half reads the sum of the pair itself,
/// which the design states for the whole domain (<c>design.md</c>: the 40 Hz–5 kHz span of an aligned LR24).</summary>
public sealed record Lr24SumCase(double CrossingHz, int ProcessorSampleRateHz);

/// <summary>
/// One arrival per role and side, in ms, covering BOTH signs of the left/right difference — the left channel earlier than
/// the right and later than it — so Property 30's offset rule is exercised on both.
/// </summary>
public sealed record BothSignsCase(
    double MidbassLeft,
    double MidbassRight,
    double MidrangeLeft,
    double MidrangeRight,
    double TweeterLeft,
    double TweeterRight);

/// <summary>
/// Generators of Properties 29–31 (Req. 15.1–15.8, 15.12, 15.13): synthetic junctions whose ways are analytic filters and
/// delays, minimax score tables, and crossing/rate pairs for the ideal Linkwitz-Riley pair.
/// </summary>
public static class CrossoverPlannerGenerators
{
    private static readonly int[] Rates = [48_000, 96_000, 192_000];

    /// <summary>A midbass↔midrange or mid↔tweeter junction whose plants are analytic Butterworth edges plus delays.</summary>
    public static Arbitrary<UpperJunctionCase> UpperJunctions() =>
        Arb.From(
            from midbassMid in Arb.Generate<bool>()
            from lowerCorner in Gen.Choose(150, 600)
            from upperCorner in Gen.Choose(150, 600)
            from leftDelay in Gen.Choose(0, 30)
            from rightDelay in Gen.Choose(0, 30)
            from points in Gen.Choose(1, 3)
            select BuildUpper(
                midbassMid ? JunctionClass.MidbassMid : JunctionClass.MidTweeter,
                lowerCorner, upperCorner, leftDelay / 100.0, rightDelay / 100.0, points));

    /// <summary>A table of two-sided scores whose fields span wide ranges and include exact repeats.</summary>
    public static Arbitrary<MinimaxCase> MinimaxTables() =>
        Arb.From(
            from count in Gen.Choose(1, 6)
            from rows in Gen.ArrayOf(count, Scores())
            select new MinimaxCase(rows.Select((row, index) => row with { Key = $"c{index}" }).ToArray()));

    /// <summary>
    /// Arrivals per role and side where the left/right difference takes BOTH signs: whether the left arrives before the
    /// right and by how much is drawn, so a rule that only handled one sign would fail.
    /// </summary>
    public static Arbitrary<BothSignsCase> BothSigns() =>
        Arb.From(
            from midbassDelta in Gen.Choose(-60, 60)
            from midrangeDelta in Gen.Choose(-60, 60)
            from tweeterDelta in Gen.Choose(-60, 60)
            from baseMs in Gen.Choose(0, 30)
            select new BothSignsCase(
                baseMs / 10.0,
                (baseMs + midbassDelta) / 10.0,
                baseMs / 10.0,
                (baseMs + midrangeDelta) / 10.0,
                baseMs / 10.0,
                (baseMs + tweeterDelta) / 10.0));

    /// <summary>
    /// A corner inside the MID↔TWEETER class's admissible intersection and one of the three rates, as Property 31's
    /// pipeline half reads it. The class is fixed to the one the real <c>Plan(...)</c> can honestly deliver the ideal pair
    /// from (see the property's own scope note): drawing the bass or the midbass↔mid class here would hand the property a
    /// draw the engine refuses under its own rules, and the only ways out of that are a silent <c>return;</c> — which
    /// asserts on nothing — or a stubbed solver, which is the tautology the property exists to prevent. Every draw is
    /// therefore a valid case, and all 100 of them assert.
    ///
    /// The corner is a whole hertz inside the INTERSECTION of the class's two windows ([2000, 5000] Hz, not the low-pass
    /// window's [1600, 5000]): a coincident pair puts the same corner on both edges, so a high-pass at 1944 Hz is correctly
    /// refused by the class's own <see cref="JunctionClass.HighPassBounds"/> (design C3) and must not be drawn.
    /// </summary>
    public static Arbitrary<Lr24Case> Lr24Pairs() =>
        Arb.From(
            from rate in Gen.Elements(Rates)
            from crossing in CrossingWithin(JunctionClass.MidTweeter, rate)
            select new Lr24Case(JunctionClass.MidTweeter, crossing, rate));

    /// <summary>
    /// A corner anywhere in the ideal pair's physical domain, 40 Hz to 5 kHz, and one of the three rates. This is the
    /// DOMAIN the design states for an aligned Linkwitz-Riley 24 dB/oct pair, independent of which junction class the
    /// corner would serve, so the property reads the pair's own sum instead of the pipeline's.
    /// </summary>
    public static Arbitrary<Lr24SumCase> Lr24Sums() =>
        Arb.From(
            from rate in Gen.Elements(Rates)
            from crossing in Gen.Choose(40, 5_000)
            select new Lr24SumCase(crossing, rate));

    // A whole-hertz corner inside the INTERSECTION of the class's two windows, below Nyquist. A coincident pair puts the same
    // corner on both edges, so the corner has to be legal for the low-pass AND the high-pass: for the mid↔tweeter class that
    // is [2000, 5000] Hz, not the low-pass window's [1600, 5000] — a high-pass at 1944 Hz is correctly refused by the class's
    // own HighPassBounds (design C3), and drawing it would feed the property a case its own rules reject.
    private static Gen<double> CrossingWithin(JunctionClass junction, int rate)
    {
        double lo = Math.Max(junction.LowPassBounds.Lo, junction.HighPassBounds.Lo);
        double hi = Math.Min(junction.LowPassBounds.Hi, junction.HighPassBounds.Hi);
        int lowest = (int)Math.Ceiling(lo);
        int highest = (int)Math.Floor(Math.Min(hi, rate / 2.0 * 0.45));
        return Gen.Choose(lowest, Math.Max(lowest, highest)).Select(hz => (double)hz);
    }

    /// <summary>The first side's mandatory points p1–p9 and the second's p1–p9, as a junction's points.
    /// </summary>
    public static UpperJunctionCase BuildUpper(
        JunctionClass junction, double lowerCornerHz, double upperCornerHz, double leftDelayMs, double rightDelayMs, int points)
    {
        int rate = CrossoverCandidateSpace.ProcessorSampleRateHz;
        string[] ids = ["p1", "p2", "p3", "p4", "p5", "p6", "p7", "p8", "p9"];
        var left = new List<UpperJunctionPoint>(points);
        var right = new List<UpperJunctionPoint>(points);
        for (int i = 0; i < points; i++)
        {
            left.Add(PointAt(ids[i], junction, lowerCornerHz, upperCornerHz, leftDelayMs, rate));
            right.Add(PointAt(ids[i + 5], junction, lowerCornerHz, upperCornerHz, rightDelayMs, rate));
        }

        return new UpperJunctionCase(junction, left, right, leftDelayMs, rightDelayMs);
    }

    private static UpperJunctionPoint PointAt(
        string pointId, JunctionClass junction, double lowerCornerHz, double upperCornerHz, double delayMs, int rate)
    {
        var lowPass = new CrossoverSpec(
            CrossoverKind.LowPass,
            LowPassEdge: new CrossoverEdge(CrossoverFilterFamily.Butterworth, lowerCornerHz, 24));
        var highPass = new CrossoverSpec(
            CrossoverKind.HighPass,
            HighPassEdge: new CrossoverEdge(CrossoverFilterFamily.Butterworth, upperCornerHz, 24));
        WayPlant lower = new(pointId, delayMs, On(junction, hz => CrossoverFilter.Response(lowPass, hz, rate) *
            Phase(hz, delayMs)));
        WayPlant upper = new(pointId, delayMs, On(junction, hz => CrossoverFilter.Response(highPass, hz, rate) *
            Phase(hz, delayMs)));
        return new UpperJunctionPoint(lower, upper);
    }

    private static System.Numerics.Complex Phase(double hz, double delayMs) =>
        System.Numerics.Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * delayMs / 1000.0);

    private static PointSpectrum On(JunctionClass junction, Func<double, System.Numerics.Complex> response)
    {
        double[] grid = JunctionReader.GridOf(junction);
        var values = new System.Numerics.Complex?[grid.Length];
        for (int i = 0; i < grid.Length; i++)
        {
            values[i] = response(grid[i]);
        }

        return new PointSpectrum(Array.AsReadOnly(grid), Array.AsReadOnly(values), CrossoverCandidateSpace.ProcessorSampleRateHz);
    }

    private static Gen<SideScores> Scores() =>
        from left in Gen.Choose(-400, 400)
        from right in Gen.Choose(-400, 400)
        from same in Arb.Generate<bool>()
        select new SideScores("c", left / 100.0, same ? left / 100.0 : right / 100.0);
}
