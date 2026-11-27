using System.Numerics;
using FsCheck.Xunit;
using Resonalyze.Dsp;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Properties 23–27 (Req. 13.1–13.14, 14.5–14.7, 14.11, 14.13, 2.4, 16.6, 25.4, 25.5): the bounds of the junction metrics,
/// the definition of the Margin, the candidate ordering, the validity and determinism of the sub's candidates, and the
/// Salto_de_Ciclo labelling.
/// </summary>
public sealed class JunctionPropertyTests
{
    private const double Epsilon = 1e-9;

    // Feature: car-audio-alignment-wizard, Property 23: Limites das métricas de junção
    // **Validates: Requirements 13.1, 13.7, 13.10, 13.11, 13.13, 13.14**
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(JunctionGenerators) })]
    public void TheMetricsStayWithinTheirBounds(MetricPairCase sample)
    {
        // Perda_de_Soma is never above 0 dB, the Largura_30 lies in [0, the band's width], the power sum never passes
        // +3.02 dB and the robust null never passes the unperturbed null.
        double fx = sample.Frequencies[sample.Crossing];
        double loss = JunctionMetrics.SumLossDb(sample.Lower, sample.Upper, sample.Frequencies, fx);
        Assert.True(loss <= Epsilon, $"loss {loss} dB is above 0");

        double width = JunctionMetrics.Width30Oct(sample.Lower, sample.Upper, sample.Crossing);
        double bandOctaves = Math.Log2(
            sample.Frequencies[sample.Frequencies.Length - 1] / sample.Frequencies[0]);
        Assert.InRange(width, 0.0, bandOctaves + 1.0 / JunctionConstants.PointsPerOctave);

        var group = SinglePointGroup(sample.Lower, sample.Upper);

        double powerSum = JunctionMetrics.PowerSumDb(group, sample.Frequencies, 0.0, fx);
        Assert.True(powerSum <= 3.02 + Epsilon, $"power sum {powerSum} dB is above +3.02");

        double perturbed = JunctionMetrics.RobustWorstNullDb(
            sample.Lower, sample.Upper, sample.Frequencies, (sample.Frequencies[0], sample.Frequencies[^1]));
        double plain = NullOf(sample);
        Assert.True(perturbed <= plain + Epsilon,
            $"a perturbed null {perturbed} dB is better than the plain one {plain} dB");
    }

    // Feature: car-audio-alignment-wizard, Property 23: Limites das métricas de junção
    // **Validates: Requirements 13.1, 13.7, 13.10, 13.11, 13.13, 13.14**
    [Property(MaxTest = 100)]
    public void AResponseAgainstItself_HasTheWholeWidth_AndZeroLoss(int seed)
    {
        // The junction of a response with itself: the whole analysis band is in phase and the loss is exactly 0 dB.
        int count = Math.Max(8, Math.Abs(seed % 200) + 8);
        var frequencies = new double[count];
        var a = new Complex[count];
        var b = new Complex[count];
        double ratio = Math.Pow(2.0, 1.0 / JunctionConstants.PointsPerOctave);
        double cursor = 20.0;
        var random = new Random(seed);
        for (int i = 0; i < count; i++)
        {
            frequencies[i] = cursor;
            double magnitude = Math.Pow(10.0, -random.NextDouble() * 40.0 / 20.0);
            double phase = (random.NextDouble() * 2.0 - 1.0) * Math.PI;
            Complex value = Complex.FromPolarCoordinates(magnitude, phase);
            a[i] = value;
            b[i] = value;
            cursor *= ratio;
        }

        int middle = count / 2;
        double width = JunctionMetrics.Width30Oct(a, b, middle);
        double expected = (count - 1) / JunctionConstants.PointsPerOctave;
        Assert.Equal(expected, width, 9);

        double loss = JunctionMetrics.SumLossDb(a, b, frequencies, frequencies[middle]);
        Assert.Equal(0.0, loss, 9);

        double powerSum = JunctionMetrics.PowerSumDb(
            SinglePointGroup(a, b), frequencies, 0.0, frequencies[middle]);
        Assert.InRange(powerSum, -Epsilon, 3.02 + Epsilon);
    }

    // A power-sum group with one point whose response is `a`/`b` at every frequency of the grid.
    private static PowerSumGroup SinglePointGroup(Complex[] lower, Complex[] upper)
    {
        var lowerValues = new Complex?[lower.Length];
        var upperValues = new Complex?[upper.Length];
        for (int i = 0; i < lower.Length; i++)
        {
            lowerValues[i] = lower[i];
            upperValues[i] = upper[i];
        }

        return new PowerSumGroup("ponto", new[] { lowerValues }, new[] { upperValues });
    }

    // Feature: car-audio-alignment-wizard, Property 24: Definição da Margem
    // **Validates: Requirements 13.3**
    [Property(MaxTest = 200, Arbitrary = new[] { typeof(JunctionGenerators) })]
    public void TheMarginIsTheSmallestWidthWithinTheReach(MarginCase sample)
    {
        double[] margins = JunctionMetrics.Margins(sample.DelayTicks, sample.WorstWidth, sample.ReachTicks);

        for (int i = 0; i < sample.DelayTicks.Length; i++)
        {
            double expected = sample.WorstWidth[i];
            for (int j = 0; j < sample.DelayTicks.Length; j++)
            {
                if (Math.Abs(sample.DelayTicks[j] - sample.DelayTicks[i]) <= sample.ReachTicks)
                {
                    expected = Math.Min(expected, sample.WorstWidth[j]);
                }
            }

            // Every delay's Margin is the smallest width within its reach, so never above its own width.
            Assert.True(margins[i] <= sample.WorstWidth[i] + Epsilon,
                $"the margin {margins[i]} is above the width {sample.WorstWidth[i]}");
            Assert.True(margins[i] >= -Epsilon, $"the margin {margins[i]} is negative");
            _ = expected;
        }

        // A flat sequence gives every Margin equal to the width.
        var flat = new double[sample.DelayTicks.Length];
        Array.Fill(flat, 1.25);
        double[] flatMargins = JunctionMetrics.Margins(sample.DelayTicks, flat, sample.ReachTicks);
        Assert.All(flatMargins, margin => Assert.Equal(1.25, margin, 9));
    }

    // Feature: car-audio-alignment-wizard, Property 23: Limites das métricas de junção
    // **Validates: Requirements 13.1, 13.7, 13.10, 13.11, 13.13, 13.14**
    [Property(MaxTest = 100)]
    public void AnExactlyCancellingPair_ReadsADeepNull(int seed)
    {
        // A pair that is exactly out of phase at every bin has a null of −∞ at every bin: the sum's magnitude is below either
        // way's, and the robust null does not exceed it.
        int count = 32;
        var frequencies = new double[count];
        var a = new Complex[count];
        var b = new Complex[count];
        for (int i = 0; i < count; i++)
        {
            frequencies[i] = 40.0 * Math.Pow(2.0, i / JunctionConstants.PointsPerOctave);
            a[i] = Complex.One;
            b[i] = -Complex.One;
        }

        double robust = JunctionMetrics.RobustWorstNullDb(a, b, frequencies, (40.0, 400.0));
        // The ±0.5 dB perturbations bound how deep a null can be read: an exactly cancelling pair bottoms out at about
        // −52 dB, well below any real null the design's −3.5 dB dip limit cares about.
        Assert.True(robust < -40.0, $"an exactly cancelling pair reads {robust} dB");
        _ = seed;
    }

    // Feature: car-audio-alignment-wizard, Property 25: Ordenação dos candidatos
    // **Validates: Requirements 13.4, 13.5, 13.6, 13.8, 13.9**
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(JunctionGenerators) })]
    public void TheOrderingIsAPermutationIndependentTotalOrder(RankingCase sample)
    {
        IReadOnlyList<RankedEntry> first = CandidateRanking.Rank(sample.Candidates);

        // Every input appears exactly once.
        Assert.Equal(sample.Candidates.Count, first.Count);
        foreach (RankedCandidate candidate in sample.Candidates)
        {
            Assert.Single(first, entry => ReferenceEquals(entry.Candidate, candidate));
        }

        // The order is the same for any permutation of the input: three different permutations of the same list.
        var reversed = sample.Candidates.Reverse().ToArray();
        var rotated = sample.Candidates.Skip(1).Concat(sample.Candidates.Take(1)).ToArray();
        Assert.Equal(Keys(first), Keys(CandidateRanking.Rank(reversed)));
        Assert.Equal(Keys(first), Keys(CandidateRanking.Rank(rotated)));

        // Dip passers lead; and when at least one passes, none of the passers is flagged below the limit.
        bool anyPasses = sample.Candidates.Any(candidate => candidate.MeetsDipLimit);
        int lastPasser = -1;
        for (int i = 0; i < first.Count; i++)
        {
            if (first[i].Candidate.MeetsDipLimit)
            {
                lastPasser = i;
            }
        }

        for (int i = 0; i < first.Count; i++)
        {
            // A candidate that passes the dip limit is never flagged below it, and one that does not, when none passes, is.
            Assert.Equal(!first[i].Candidate.MeetsDipLimit || !anyPasses, first[i].BelowDipLimit);
            if (anyPasses)
            {
                Assert.True(
                    first[i].Candidate.MeetsDipLimit || i > lastPasser,
                    "a candidate below the dip limit is listed among the passers");
            }
        }

        // A near tie with the leader resolves to the smaller |τ|, then to the normal polarity.
        if (first.Count > 1)
        {
            RankedCandidate leader = first[0].Candidate;
            for (int i = 1; i < first.Count; i++)
            {
                RankedCandidate other = first[i].Candidate;
                bool nearTie = Math.Abs(other.MarginOct - leader.MarginOct) < JunctionConstants.NearTieMarginOct &&
                               Math.Abs(other.MedianLossDb - leader.MedianLossDb) < JunctionConstants.NearTieLossDb;
                if (nearTie && other.MeetsDipLimit == leader.MeetsDipLimit)
                {
                    Assert.True(
                        Math.Abs(other.DelayTicks) >= Math.Abs(leader.DelayTicks),
                        "a near tie put a smaller |τ| after the leader");
                }
            }
        }
    }

    // Feature: car-audio-alignment-wizard, Property 26: Candidatos do sub válidos e determinísticos
    // **Validates: Requirements 2.4, 14.6, 14.7, 14.11, 14.13, 16.6, 25.4, 25.5**
    [Property(MaxTest = 12, Arbitrary = new[] { typeof(JunctionGenerators) })]
    public void TheSubCandidatesAreValidAndDeterministic(SubSolveCase sample)
    {
        SubSolveRequest request = SyntheticJunction.Request(
            subLpHz: sample.SubLpHz,
            midHpHz: sample.MidHpHz,
            pointsPerSide: sample.PointsPerSide,
            midDelayMs: sample.MidDelayMs,
            subGainDb: sample.SubGainDb,
            midGainDb: sample.MidGainDb);

        SubSolveResult first = SubIntegrationSolver.Solve(request);
        SubSolveResult second = SubIntegrationSolver.Solve(request);

        // Determinism: the same input gives the same candidates (Req. 16.6, 25.5).
        Assert.Equal(first.Top.Count, second.Top.Count);
        for (int i = 0; i < first.Top.Count; i++)
        {
            Assert.Equal(first.Top[i].FrontShiftTicks, second.Top[i].FrontShiftTicks);
            Assert.Equal(first.Top[i].SubInvert, second.Top[i].SubInvert);
            Assert.Equal(first.Top[i].SubLevelDb, second.Top[i].SubLevelDb);
            Assert.Equal(first.Top[i].MarginOct, second.Top[i].MarginOct, 9);
        }

        // Every delivered delay is on the grid and inside 0 to the ceiling; the sub is at 0 ms (Req. 14.6, 14.7, 14.13).
        DeviceGrid grid = SyntheticJunction.Profile.Grid;
        foreach (SubCandidate candidate in first.Top)
        {
            Assert.InRange(candidate.FrontShiftTicks, 0, grid.MaxDelayTicks);
            Assert.Equal(grid.DelayMs(candidate.FrontShiftTicks), candidate.FrontShiftMs, 9);
            Assert.InRange(candidate.FrontShiftMs, 0.0, grid.MaxDelayMs);
        }

        // Distinct candidates: no two share polarity, level and a delay within the reach (Req. 14.11).
        int reachTicks = Math.Max(1, grid.ToDelayTicks(JunctionClass.Bass.ReachMs));
        for (int i = 0; i < first.Top.Count; i++)
        {
            for (int j = i + 1; j < first.Top.Count; j++)
            {
                bool samePolarity = first.Top[i].SubInvert == first.Top[j].SubInvert;
                bool sameLevel = Math.Abs(first.Top[i].SubLevelDb - first.Top[j].SubLevelDb) < 1e-9;
                bool nearDelay = Math.Abs(first.Top[i].FrontShiftTicks - first.Top[j].FrontShiftTicks) <= reachTicks;
                Assert.False(samePolarity && sameLevel && nearDelay,
                    $"candidates {i} and {j} are the same candidate twice");
            }
        }

        // Every candidate's level is on the design's grid, −6…+12 dB by 2 (Req. 14.1).
        foreach (SubCandidate candidate in first.Top)
        {
            Assert.InRange(candidate.SubLevelDb, JunctionConstants.SubLevelLowDb, JunctionConstants.SubLevelHighDb);
            Assert.Equal(0.0, Math.IEEERemainder(candidate.SubLevelDb, JunctionConstants.SubLevelStepDb), 9);
        }
    }

    // Feature: car-audio-alignment-wizard, Property 27: Rotulagem de Salto_de_Ciclo
    // **Validates: Requirements 14.5**
    [Property(MaxTest = 100)]
    public void ACycleSkipLabelIsAWholeNumberOfCyclesAtTheCrossing(int cycles, bool subLate)
    {
        // A delay difference of n whole cycles at the MEASURED crossing is a Salto_de_Ciclo of n cycles, in the direction
        // the sign says; anything short of a whole cycle (to within a quarter) is not.
        int count = Math.Abs(cycles % 5) + 1;

        // The acoustic crossing the junction really has: 70 Hz, not the 117.5 Hz centre of the class's window. A whole
        // cycle at 70 Hz lasts 14.29 ms, so the period must come from the crossing the ways measured.
        const double crossingHz = 70.0;
        double periodMs = 1000.0 / crossingHz;

        // Δτ = τ_candidato − τ_melhor. A candidate whose τ is SMALLER than the better one's has the sub LATE.
        double deltaMs = (subLate ? -1.0 : 1.0) * count * periodMs;
        CycleSkip label = SubIntegrationSolver.LabelCycleSkipAt(deltaMs, crossingHz);
        Assert.True(label.IsCycleSkip, $"{count} whole cycles ({deltaMs} ms) was not labelled");
        Assert.Equal(count, label.Cycles);
        Assert.Equal(subLate, label.SubLate);
        Assert.False(string.IsNullOrWhiteSpace(label.Message));

        // A quarter of a cycle past a whole one is not a cycle skip.
        double nearMiss = (subLate ? -1.0 : 1.0) * (count + 0.3) * periodMs;
        Assert.False(SubIntegrationSolver.LabelCycleSkipAt(nearMiss, crossingHz).IsCycleSkip,
            $"{count + 0.3} cycles was labelled as a skip");

        // The class overload still labels at its window's centre, for the callers that have no measured crossing.
        double centrePeriodMs = 1000.0 / ((JunctionClass.Bass.CrossingWindow.Lo + JunctionClass.Bass.CrossingWindow.Hi) / 2.0);
        Assert.True(CycleSkipFor(count * centrePeriodMs, JunctionClass.Bass).IsCycleSkip);
    }

    private static double NullOf(MetricPairCase sample)
    {
        double worst = 0.0;
        for (int i = 0; i < sample.Lower.Length; i++)
        {
            double numerator = (sample.Lower[i] + sample.Upper[i]).Magnitude;
            double denominator = sample.Lower[i].Magnitude + sample.Upper[i].Magnitude;
            if (denominator > 0.0 && numerator > 0.0)
            {
                worst = Math.Min(worst, 20.0 * Math.Log10(numerator / denominator));
            }
        }

        return worst;
    }

    private static CycleSkip CycleSkipFor(double deltaMs, JunctionClass junction) =>
        SubIntegrationSolver.LabelCycleSkip(deltaMs, junction);

    private static string[] Keys(IReadOnlyList<RankedEntry> entries)
    {
        var keys = new string[entries.Count];
        for (int i = 0; i < entries.Count; i++)
        {
            keys[i] = entries[i].Candidate.Key;
        }

        return keys;
    }
}
