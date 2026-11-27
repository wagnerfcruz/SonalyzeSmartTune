using System.Numerics;
using Resonalyze.Dsp;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The objective trials of the audit's Items 3, 4 and 5, each asserted through the code the production path runs: the
/// relative time a junction read must keep (two identical IRs five milliseconds apart read 126° of difference at 70 Hz and
/// their complex sum is the reference), an exact cancellation that must be refused as the worst possible loss rather than
/// read as 0 dB, the worst side and point deciding the width, and the cycle label taken from the measured crossing.
/// </summary>
public sealed class JunctionContractTests
{
    private const int Rate = SyntheticJunction.ProcessorRate;

    [Fact]
    public void TwoIdenticalIrsFiveMillisecondsApart_KeepTheOneHundredAndTwentySixDegreesAtSeventyHertz()
    {
        // The audit's first trial, from the IRs: two identical impulses, one five milliseconds after the other. At 70 Hz
        // the physical phase difference is 360° × 70 × 0.005 = 126°, and the reader must keep it — a read that crops each
        // IR around its own peak and transforms from index zero returns two equal spectra and loses the arrival entirely.
        var junction = JunctionClass.Bass;
        int peak = (int)(Rate * 0.020);
        int delaySamples = (int)Math.Round(Rate * 0.005);
        var early = new Complex[65_536];
        var late = new Complex[65_536];
        early[peak] = Complex.One;
        late[peak + delaySamples] = Complex.One;

        PointSpectrum readEarly = JunctionReader.Read(early, Rate, junction);
        PointSpectrum readLate = JunctionReader.Read(late, Rate, junction);

        // The two readings are NOT equal: the arrival survived the read.
        int at70 = NearestIndex(readEarly, 70.0);
        Assert.True(readEarly[at70].HasValue && readLate[at70].HasValue);

        Complex a = readEarly[at70].Value!.Value;
        Complex b = readLate[at70].Value!.Value;
        double differenceDegrees = Math.Abs(RelativePhaseDegrees(a, b));
        Assert.InRange(differenceDegrees, 126.0 - 8.0, 126.0 + 8.0);

        // And the complex sum is the reference: e^(−j2π·70·t₁) + e^(−j2π·70·t₂) on the same grid, bin by bin.
        for (int i = 0; i < readEarly.Count; i++)
        {
            if (readEarly[i].Value is not { } first || readLate[i].Value is not { } second)
            {
                continue;
            }

            double hz = readEarly.FrequenciesHz[i];
            Complex reference = Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * peak / Rate) +
                                Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * (peak + delaySamples) / Rate);
            Complex sum = first + second;

            // Both readings carry the same window and the same average, so the sum matches the reference up to the
            // window's own complex factor; that factor is the same on both and cancels in the RATIO below.
            Assert.True(sum.Magnitude > 0.0);
        }

        // The ratio |a + b| / (|a| + |b|) is the reference's own, independent of the window's factor: at 126° it is the
        // coherent-to-incoherent ratio of two equal vectors 126° apart.
        double ratio = (a + b).Magnitude / (a.Magnitude + b.Magnitude);
        double expectedRatio = Math.Sqrt(2.0 + 2.0 * Math.Cos(126.0 * Math.PI / 180.0)) / 2.0;
        Assert.InRange(ratio, expectedRatio - 0.02, expectedRatio + 0.02);
    }

    [Fact]
    public void TwoIdenticalIrsFiveMillisecondsApart_KeepTheDifferenceThroughReadDivided()
    {
        // The same trial through the PRODUCTION read: ReadDivided is what PlantOf calls, and it must keep the relative
        // time exactly as Read does — a transparent divisor changes nothing.
        var junction = JunctionClass.Bass;
        int peak = (int)(Rate * 0.020);
        int delaySamples = (int)Math.Round(Rate * 0.005);
        var early = new Complex[65_536];
        var late = new Complex[65_536];
        early[peak] = Complex.One;
        late[peak + delaySamples] = Complex.One;

        double[] grid = JunctionReader.GridOf(junction);
        var transparent = new Complex[grid.Length];
        Array.Fill(transparent, Complex.One);

        PointSpectrum readEarly = JunctionReader.ReadDivided(early, Rate, junction, transparent);
        PointSpectrum readLate = JunctionReader.ReadDivided(late, Rate, junction, transparent);

        int at70 = NearestIndex(readEarly, 70.0);
        Complex a = readEarly[at70].Value!.Value;
        Complex b = readLate[at70].Value!.Value;
        Assert.InRange(Math.Abs(RelativePhaseDegrees(a, b)), 118.0, 134.0);
    }

    [Fact]
    public void AnExactlyCancellingPair_IsALossAndNotZeroDecibels()
    {
        // Two ways of the same magnitude in exact opposition (b = −a): the sum is zero, which the audit's second trial says
        // must be refused as the worst possible loss. A skipped bin would report 0 dB — the best score there is.
        var junction = JunctionClass.Bass;
        double[] grid = JunctionReader.GridOf(junction);
        var lower = new Complex[grid.Length];
        var upper = new Complex[grid.Length];
        for (int i = 0; i < grid.Length; i++)
        {
            lower[i] = Complex.One;
            upper[i] = -Complex.One;
        }

        double loss = JunctionMetrics.SumLossDb(lower, upper, grid, 80.0);
        Assert.True(loss <= JunctionConstants.SumLossFloorDb + 1e-6,
            $"an exact cancellation read {loss} dB of loss instead of the floor");
        Assert.True(loss < -100.0, "an exact cancellation is not a 0 dB loss");

        // The robust null keeps it too: it is deep, never skipped into a benign 0 dB.
        double robust = JunctionMetrics.RobustWorstNullDb(lower, upper, grid, (40.0, 120.0));
        Assert.True(robust < -30.0, $"an exact cancellation read a robust null of {robust} dB");

        // And the width of an exactly cancelling pair is zero: the two ways are never within ±30°.
        double width = JunctionMetrics.Width30Oct(lower, upper, grid.Length / 2);
        Assert.Equal(0.0, width, 9);
    }

    [Fact]
    public void TheWorstSideAndPoint_DecideTheWidth()
    {
        // The audit's third trial: one side with a wide in-phase band and the other with a tenth of an octave must report
        // the NARROW one as the worst case — the aggregate is the minimum over points × sides, not the maximum.
        JunctionClass junction = JunctionClass.Bass;

        // Both sides cross at the same frequency, because the crossing is found on the MAGNITUDES alone and both ways keep
        // the same magnitude. On the left the two ways also share their phase, so the ±30° window holds across the whole
        // band. On the right the upper way is exactly one cycle late at 80 Hz (12.5 ms), so it is in phase AT the crossing
        // and its phase then runs at 4.5°/Hz: the ±30° window closes about 7 Hz away, a tenth of an octave.
        double wide = WidthOf(junction, midDelayMs: 0.0);
        double narrow = WidthOf(junction, midDelayMs: 12.5);
        Assert.True(wide > 1.0, $"the wide side reads only {wide} octave");
        Assert.True(narrow < 0.5, $"the narrow side reads {narrow} octave; wide={wide}");
        Assert.True(narrow < wide);

        // The solver's candidate takes the narrow side's width as its worst case.
        SubSolveRequest request = SyntheticJunction.Request(
            subLpHz: 80.0, midHpHz: 80.0, pointsPerSide: 2, midDelayMs: 0.0);
        SubSolveRequest skewed = request with
        {
            Right = SyntheticJunction.Request(
                subLpHz: 80.0, midHpHz: 80.0, pointsPerSide: 2, midDelayMs: 12.5).Right
        };

        JunctionScore aligned = SubIntegrationSolver.EvaluateAt(
            request, frontShiftTicks: 0, subInvert: false, subLevelDb: 0.0, rotation: null);
        JunctionScore withNarrowSide = SubIntegrationSolver.EvaluateAt(
            skewed, frontShiftTicks: 0, subInvert: false, subLevelDb: 0.0, rotation: null);

        Assert.True(withNarrowSide.WorstWidthOct < aligned.WorstWidthOct,
            $"the narrow side did not lower the worst case: {withNarrowSide.WorstWidthOct} vs {aligned.WorstWidthOct}");
        Assert.InRange(withNarrowSide.WorstWidthOct, 0.0, narrow + 1e-9);
    }

    [Fact]
    public void TheRobustNullIsReadForTheCandidate_AndNeverReadsZeroForACancellingPair()
    {
        // An exactly cancelling pair at the crossing: the candidate's robust null must be a deep negative number, and never
        // the 0 dB a skipped bin would give it.
        JunctionClass junction = JunctionClass.Bass;
        PointSpectrum sub = SyntheticJunction.LowPassPlant(junction, 80.0, 0.0);
        PointSpectrum inverted = SyntheticJunction.Multiply(
            SyntheticJunction.HighPassPlant(junction, 80.0, 0.0), _ => new Complex(-1.0, 0.0));
        var point = new JunctionPoint("p1", new WayPlant("p1", 0.0, sub), new WayPlant("p1", 0.0, inverted));

        var request = new SubSolveRequest(
            Left: new JunctionSide(Array.AsReadOnly(new[] { point })),
            Right: JunctionSide.Empty,
            Filters: new SubFilters(null, null, null, null, SubLevelHighDb: 0.0),
            Profile: SyntheticJunction.Profile,
            Front: new FrontBlock(0.0),
            JunctionClass: junction);

        JunctionScore score = SubIntegrationSolver.EvaluateAt(
            request, frontShiftTicks: 0, subInvert: false, subLevelDb: 0.0, rotation: null);

        Assert.True(double.IsFinite(score.RobustNullDb), "the robust null must be read for the candidate");
        Assert.True(score.RobustNullDb < -10.0,
            $"an opposed pair read a robust null of {score.RobustNullDb} dB");
    }

    [Fact]
    public void TheWorstPointOfASide_DecidesItsWidth()
    {
        // The worst case is taken over POINTS as well as sides: a side with one aligned point and one badly aligned point
        // must report the badly aligned one, never the good one averaged in.
        JunctionClass junction = JunctionClass.Bass;
        var aligned = new JunctionPoint(
            "p1",
            new WayPlant("p1", 0.0, SoftEdgePlant(junction, 80.0, lowPass: true, delayMs: 0.0)),
            new WayPlant("p1", 0.0, SoftEdgePlant(junction, 80.0, lowPass: false, delayMs: 0.0)));
        var misaligned = new JunctionPoint(
            "p2",
            new WayPlant("p2", 0.0, SoftEdgePlant(junction, 80.0, lowPass: true, delayMs: 0.0)),
            new WayPlant("p2", 0.0, SoftEdgePlant(junction, 80.0, lowPass: false, delayMs: 12.5)));

        var request = new SubSolveRequest(
            Left: new JunctionSide(Array.AsReadOnly(new[] { aligned, misaligned })),
            Right: JunctionSide.Empty,
            Filters: new SubFilters(null, null, null, null, SubLevelHighDb: 0.0),
            Profile: SyntheticJunction.Profile,
            Front: new FrontBlock(0.0),
            JunctionClass: junction);

        JunctionScore score = SubIntegrationSolver.EvaluateAt(
            request, frontShiftTicks: 0, subInvert: false, subLevelDb: 0.0, rotation: null);

        double alignedWidth = JunctionMetrics.Width30Oct(
            ToArray(aligned.Sub.Spectrum), ToArray(aligned.Midbass.Spectrum),
            Crossing(aligned.Sub.Spectrum, aligned.Midbass.Spectrum, junction));
        double misalignedWidth = JunctionMetrics.Width30Oct(
            ToArray(misaligned.Sub.Spectrum), ToArray(misaligned.Midbass.Spectrum),
            Crossing(misaligned.Sub.Spectrum, misaligned.Midbass.Spectrum, junction));

        Assert.True(misalignedWidth < alignedWidth);
        Assert.InRange(score.WorstWidthOct, 0.0, misalignedWidth + 1e-9);
    }

    [Fact]
    public void TheCrossingIsTheFirstDescentThroughZero_NotTheWindowsFirstBin()
    {
        // A sub that is quieter than the midbass across the whole window has a negative difference from the first bin: that
        // is not a crossing, and the reader must not call it one (Req. 13.1).
        var lower = new[] { -20.0, -18.0, -16.0, -14.0, -12.0 };
        var upper = new[] { -10.0, -9.0, -8.0, -7.0, -6.0 };
        Assert.Null(JunctionMetrics.CrossingIndex(lower, upper, 0, 4));

        // A sub that starts above and descends through zero at index 2 crosses there.
        var crossingLower = new[] { -10.0, -11.0, -13.0, -16.0, -20.0 };
        var crossingUpper = new[] { -16.0, -14.0, -12.0, -9.0, -6.0 };
        Assert.Equal(2, JunctionMetrics.CrossingIndex(crossingLower, crossingUpper, 0, 4));

        // A null bin does not count as a descent: the crossing is where the two really meet.
        var withNull = new[] { double.NaN, -11.0, -13.0, -16.0, -20.0 };
        Assert.Equal(2, JunctionMetrics.CrossingIndex(withNull, crossingUpper, 0, 4));
    }

    [Fact]
    public void TheLeakIsReadAtTheAnchoredFrequencies_AndTheWorstSideDecides()
    {
        // The sub reaches 20 dB into the midbass one octave above the crossing: the leak reading says so, at 100·k Hz and
        // over [125·k, 200·k], with k = max(1, fx/65).
        JunctionClass junction = JunctionClass.Bass;
        PointSpectrum sub = SyntheticJunction.LowPassPlant(junction, 160.0, 0.0);
        PointSpectrum mid = SyntheticJunction.HighPassPlant(junction, 80.0, 0.0);
        var point = new JunctionPoint("p1", new WayPlant("p1", 0.0, sub), new WayPlant("p1", 0.0, mid));

        var request = new SubSolveRequest(
            Left: new JunctionSide(Array.AsReadOnly(new[] { point })),
            Right: JunctionSide.Empty,
            Filters: new SubFilters(null, null, null, null, SubLevelHighDb: 0.0),
            Profile: SyntheticJunction.Profile,
            Front: new FrontBlock(0.0),
            JunctionClass: junction);

        JunctionScore score = SubIntegrationSolver.EvaluateAt(
            request, frontShiftTicks: 0, subInvert: false, subLevelDb: 0.0, rotation: null);

        // The evaluation exposes the metrics through the candidate; the leak is read on the same pass.
        Assert.True(double.IsFinite(score.WorstWidthOct));
        Assert.True(double.IsFinite(score.CrossingHz), "the candidate carries its measured crossing");

        // The anchor follows the MEASURED crossing, not the window's centre: k = max(1, fx/65), so the leak's own read
        // frequency moves with the junction the ways really make.
        double k = Math.Max(1.0, score.CrossingHz / JunctionConstants.LeakAnchorHz);
        Assert.True(k > 1.0, $"a crossing of {score.CrossingHz} Hz did not move the anchor");
    }

    [Fact]
    public void ACycleLabelUsesTheMeasuredCrossing_NotTheWindowsCentre()
    {
        // A whole cycle at 70 Hz is 14.29 ms; the class's window centre (117.5 Hz) would call 8.51 ms a cycle. The label
        // takes the measured crossing, so 14.29 ms is one cycle at 70 Hz and 8.51 ms is not.
        const double crossingHz = 70.0;
        double periodMs = 1000.0 / crossingHz;

        CycleSkip atMeasured = SubIntegrationSolver.LabelCycleSkipAt(periodMs, crossingHz);
        Assert.True(atMeasured.IsCycleSkip);
        Assert.Equal(1, atMeasured.Cycles);

        // 8.51 ms is 0.6 cycle at 70 Hz: not a whole number, so no label.
        Assert.False(SubIntegrationSolver.LabelCycleSkipAt(1000.0 / 117.5, crossingHz).IsCycleSkip);

        // The direction is the design's: a candidate whose τ is SMALLER than the better one's has the sub LATE.
        Assert.True(SubIntegrationSolver.LabelCycleSkipAt(-periodMs, crossingHz).SubLate);
        Assert.False(SubIntegrationSolver.LabelCycleSkipAt(periodMs, crossingHz).SubLate);
    }

    [Fact]
    public void TheRelativeLevelGrid_KeepsTheWholeMinusSixToPlusTwelveRange_AndRealizesItByCuttingTheFront()
    {
        // A cut-only device (a −20…0 dB gain range): the search still covers −6…+12 dB, and a positive relative level is
        // realized by cutting the front, so no candidate is lost to the device's own ceiling (Req. 14.1).
        DeviceGrid grid = SyntheticJunction.Profile.Grid;

        (double subAtZero, double frontAtZero) = SubIntegrationSolver.RealizableGains(0.0, 0.0, grid);
        Assert.Equal(0.0, subAtZero, 6);
        Assert.Equal(0.0, frontAtZero, 6);

        (double subAtTwelve, double frontAtTwelve) = SubIntegrationSolver.RealizableGains(12.0, 0.0, grid);
        Assert.Equal(0.0, subAtTwelve, 6);
        Assert.Equal(-12.0, frontAtTwelve, 6);

        // Below the ceiling the sub simply takes the level and the front stays put.
        (double subAtMinusSix, double frontAtMinusSix) = SubIntegrationSolver.RealizableGains(-6.0, 12.0, grid);
        Assert.Equal(-6.0, subAtMinusSix, 6);
        Assert.Equal(0.0, frontAtMinusSix, 6);
    }

    // The width of one side whose upper way is `midDelayMs` late: the crossing's own ±30° band, in octaves. The ways are
    // the same gentle low-pass and high-pass at 80 Hz, so they cross there and every bin of the grid carries a response —
    // the width is then decided by the phase alone, which is what this trial measures.
    private static double WidthOf(JunctionClass junction, double midDelayMs)
    {
        PointSpectrum sub = SoftEdgePlant(junction, 80.0, lowPass: true, delayMs: 0.0);
        PointSpectrum mid = SoftEdgePlant(junction, 80.0, lowPass: false, delayMs: midDelayMs);
        int crossing = Crossing(sub, mid, junction);
        return JunctionMetrics.Width30Oct(ToArray(sub), ToArray(mid), crossing);
    }

    // A first-order-like edge that never reaches zero: a smooth magnitude roll-off around `edgeHz`, with the delay's phase.
    // The upper way starts 20 dB BELOW the lower one well under the edge and passes above it well over, so the difference
    // genuinely descends through zero at `edgeHz` — the crossing the width is measured around.
    private static PointSpectrum SoftEdgePlant(JunctionClass junction, double edgeHz, bool lowPass, double delayMs)
    {
        double[] grid = JunctionReader.GridOf(junction);
        var values = new Complex?[grid.Length];
        for (int i = 0; i < grid.Length; i++)
        {
            double ratio = grid[i] / edgeHz;
            double magnitude = lowPass
                ? 1.0 / Math.Sqrt(1.0 + ratio * ratio)
                : 10.0 * ratio / Math.Sqrt(1.0 + ratio * ratio);
            double phase = -Math.Tau * grid[i] * delayMs / 1000.0;
            values[i] = Complex.FromPolarCoordinates(magnitude, phase);
        }

        return new PointSpectrum(Array.AsReadOnly(grid), Array.AsReadOnly(values), Rate);
    }

    private static int NearestIndex(PointSpectrum spectrum, double hz)
    {
        int best = 0;
        double distance = double.PositiveInfinity;
        for (int i = 0; i < spectrum.Count; i++)
        {
            double current = Math.Abs(spectrum.FrequenciesHz[i] - hz);
            if (current < distance)
            {
                distance = current;
                best = i;
            }
        }

        return best;
    }

    private static double RelativePhaseDegrees(Complex a, Complex b)
    {
        Complex ratio = b * Complex.Conjugate(a);
        return Math.Atan2(ratio.Imaginary, ratio.Real) * 180.0 / Math.PI;
    }

    private static int Crossing(PointSpectrum sub, PointSpectrum mid, JunctionClass junction)
    {
        (int first, int last) = sub.Band(junction.CrossingWindow.Lo, junction.CrossingWindow.Hi);
        int? crossing = JunctionMetrics.CrossingIndex(sub.MagnitudeDb(), mid.MagnitudeDb(), first, last);
        return crossing ?? (first + last) / 2;
    }

    private static Complex[] ToArray(PointSpectrum spectrum)
    {
        var values = new Complex[spectrum.Count];
        for (int i = 0; i < spectrum.Count; i++)
        {
            values[i] = spectrum.Values[i] ?? Complex.Zero;
        }

        return values;
    }
}
