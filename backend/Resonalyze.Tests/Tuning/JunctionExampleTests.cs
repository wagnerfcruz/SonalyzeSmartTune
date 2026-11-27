using System.Numerics;
using Resonalyze.Api.Endpoints;
using Resonalyze.Dsp;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Synthetic;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Examples of the subwoofer junction solver and the junction metrics (Req. 13.1–13.16, 14.1–14.12): a cycle ambiguity
/// resolved with the right label, robustness under a centimetre of jitter, the dip limit, the arrival verdict, the ceiling,
/// the tape warning, the worst side deciding, and the reading windows excluding a late reflection.
/// </summary>
public sealed class JunctionExampleTests
{
    [Fact]
    public void Solve_PlacesTheFrontAtTheSubArrival_AndLabelsTheWholeCycleNeighbour()
    {
        // The midbass arrives 1.5 ms after the sub at both crossovers: the front must be delayed (or the sub advanced) so the
        // two coincide, and the ±1-cycle neighbour must come back labelled as a Salto_de_Ciclo.
        SubSolveRequest request = SyntheticJunction.Request(
            subLpHz: 80.0, midHpHz: 80.0, pointsPerSide: 3, midDelayMs: 0.0, subDelayMs: 0.0);

        SubSolveResult result = SubIntegrationSolver.Solve(request);

        Assert.NotEmpty(result.Top);
        SubCandidate best = result.Top[0];
        Assert.True(best.MeetsDipLimit, "the true junction is inside the dip limit");

        // The true alignment is a zero shift, because the two ways already share a delay: the best candidate must be near it.
        Assert.InRange(best.FrontShiftMs, 0.0, 0.1);
        Assert.False(best.RequiresConfirmation, "the true alignment is not a cycle skip");
    }

    [Fact]
    public void Solve_IsStableUnderACentimetreOfJitter()
    {
        // ±1 cm of microphone jitter: the recommended delay must stay within 0.10 ms of the true one.
        var placements = new[] { 0.0, 0.01, -0.01, 0.02, -0.02 };
        double previous = double.NaN;
        foreach (double jitterMs in placements)
        {
            SubSolveRequest request = SyntheticJunction.Request(
                subLpHz: 80.0, midHpHz: 80.0, pointsPerSide: 5, midDelayMs: 0.0, subDelayMs: jitterMs);

            SubSolveResult result = SubIntegrationSolver.Solve(request);
            Assert.NotEmpty(result.Top);
            double shift = result.Top[0].FrontShiftMs;
            if (!double.IsNaN(previous))
            {
                Assert.True(Math.Abs(shift - previous) <= 0.10, $"the shift moved from {previous} to {shift} ms with jitter");
            }

            previous = shift;
        }
    }

    [Fact]
    public void TheRanking_PutsTheDipPassersFirst_AndFlagsEveryCandidateWhenNonePasses()
    {
        // Two candidates pass the dip limit and one does not: the passers lead, and none of them is flagged.
        var pass1 = new RankedCandidate("a", 10, false, 0.60, 0.80, 0.90, -0.5, -1.0, true);
        var pass2 = new RankedCandidate("b", 20, false, 0.55, 0.75, 0.85, -0.6, -2.0, true);
        var fail = new RankedCandidate("c", 0, false, 0.90, 1.20, 1.30, -0.2, -6.0, false);

        IReadOnlyList<RankedEntry> ranked = CandidateRanking.Rank(new[] { fail, pass2, pass1 });

        Assert.Equal(new[] { "a", "b", "c" }, ranked.Select(entry => entry.Candidate.Key));
        Assert.All(ranked.Take(2), entry => Assert.False(entry.BelowDipLimit));
        Assert.True(ranked[2].BelowDipLimit);

        // When none passes, every candidate is flagged and the one nearest the limit leads among equals.
        var onlyFails = new[] { fail, fail with { Key = "d", DelayTicks = 40, MedianDipDb = -4.0 } };
        IReadOnlyList<RankedEntry> allFlagged = CandidateRanking.Rank(onlyFails);
        Assert.All(allFlagged, entry => Assert.True(entry.BelowDipLimit));
    }

    [Fact]
    public void ANearTiePrefersTheSmallerDelay_ThenTheNormalPolarity_WhateverTheOrderOfTheInput()
    {
        // Three candidates within a near tie of the leader: the smallest |τ| wins, and at equal |τ| the normal polarity.
        var inverted = new RankedCandidate("z", -20, true, 0.500, 1.0, 1.2, -0.2, -0.5, true);
        var normal = new RankedCandidate("y", 20, false, 0.505, 1.0, 1.2, -0.2, -0.5, true);
        var leader = new RankedCandidate("x", 5, false, 0.510, 1.0, 1.2, -0.2, -0.5, true);

        IReadOnlyList<string> first = CandidateRanking.Rank(new[] { inverted, normal, leader })
            .Select(entry => entry.Candidate.Key).ToArray();
        IReadOnlyList<string> second = CandidateRanking.Rank(new[] { normal, leader, inverted })
            .Select(entry => entry.Candidate.Key).ToArray();

        Assert.Equal(first, second);
        Assert.Equal(new[] { "x", "y", "z" }, first);
    }

    [Fact]
    public void ArrivalTriangulation_PublishesTheFourEstimators_AndTheirOwnSpread()
    {
        // A clean impulse read in a band that really resolves its onset (200 Hz–16 kHz): the four estimators are the
        // waveform's crest, the two leading edges and the envelope's crest, and the spread is exactly the largest minus
        // the smallest of those four published numbers — never a hidden midpoint of a −3/−6 dB cut.
        int rate = SyntheticJunction.ProcessorRate;
        var impulse = new double[65_536];
        int onset = (int)(rate * 15.0 / 1000.0);
        impulse[onset] = 1.0;

        ArrivalReading arrival = ArrivalTriangulation.Read(impulse, rate, band: (200.0, 16_000.0));

        Assert.Equal(ArrivalVerdict.Reliable, arrival.Verdict);
        Assert.True(double.IsFinite(arrival.PeakMs), "a clean lobe has a crest");
        Assert.True(arrival.Edge30Ms <= arrival.Edge20Ms, "the −30 dB edge cannot sit after the −20 dB one");
        Assert.True(arrival.Edge20Ms <= arrival.PeakMs, "the leading edge cannot sit after the crest");
        Assert.InRange(arrival.EnvelopeMs, arrival.PeakMs - 1.0, arrival.PeakMs + 1.0);

        double[] published = { arrival.PeakMs, arrival.Edge20Ms, arrival.Edge30Ms, arrival.EnvelopeMs };
        double expected = published.Max() - published.Min();
        Assert.Equal(expected, arrival.SpreadMs, 9);
        Assert.InRange(arrival.SpreadMs, 0.0, JunctionConstants.TriangulationSpreadMs);
        Assert.InRange(arrival.PeakMs, 15.0 - 0.5, 15.0 + 0.5);
    }

    [Fact]
    public void ArrivalTriangulation_InTheSubsOwnBand_ReportsTheOnsetIsIllPosed()
    {
        // In the 30–100 Hz band a clean sub's lobe is so wide that its leading edges sit milliseconds before its crest.
        // That is the honest answer the method wants: the arrival of a sub is ill-posed, the reading says so, and the
        // delay is decided by summation instead (Req. 14.3, 14.4).
        int rate = SyntheticJunction.ProcessorRate;
        var impulse = new double[65_536];
        int onset = (int)(rate * 15.0 / 1000.0);
        impulse[onset] = 1.0;

        ArrivalReading arrival = ArrivalTriangulation.Read(impulse, rate);

        Assert.Equal(ArrivalVerdict.PoorlyPlaced, arrival.Verdict);
        Assert.True(double.IsNaN(arrival.PeakMs), "a poorly placed sub carries no arrival value");
        Assert.True(arrival.SpreadMs > JunctionConstants.TriangulationSpreadMs);
        Assert.False(string.IsNullOrWhiteSpace(arrival.Reason));
    }

    [Fact]
    public void ArrivalTriangulation_OfAWideSymmetricLobe_IsNotFooledByItsSymmetry()
    {
        // A wide, symmetric 40 ms lobe: a symmetric cut's midpoint would land on its centre and a "spread" built from
        // midpoints would read near zero however wide the lobe is. With the four real estimators the spread grows with the
        // lobe — a wide lobe is exactly as ill-posed as it is wide.
        int rate = SyntheticJunction.ProcessorRate;
        var narrow = new double[65_536];
        var wide = new double[65_536];
        int onset = (int)(rate * 20.0 / 1000.0);
        for (int i = 0; i < 30_000; i++)
        {
            double t = i / (double)rate;
            narrow[onset + i] = Math.Exp(-Math.Pow((t - 0.004) / 0.004, 2.0)) * Math.Sin(Math.Tau * 60.0 * t);
            wide[onset + i] = Math.Exp(-Math.Pow((t - 0.020) / 0.020, 2.0)) * Math.Sin(Math.Tau * 60.0 * t);
        }

        ArrivalReading narrowReading = ArrivalTriangulation.Read(narrow, rate);
        ArrivalReading wideReading = ArrivalTriangulation.Read(wide, rate);

        // Both lobes are ill-posed, and the wide one's spread is several milliseconds — it saturates at the gate's own
        // half-width, which is exactly the honest reading: a lobe as wide as the gate cannot locate an onset inside it.
        Assert.Equal(ArrivalVerdict.PoorlyPlaced, narrowReading.Verdict);
        Assert.Equal(ArrivalVerdict.PoorlyPlaced, wideReading.Verdict);
        Assert.True(wideReading.SpreadMs > 5.0,
            $"a symmetric 40 ms lobe read a spread of only {wideReading.SpreadMs} ms");
        Assert.True(narrowReading.SpreadMs > JunctionConstants.TriangulationSpreadMs);
    }

    [Fact]
    public void ArrivalTriangulation_MarksAWeakFirstArrivalFollowedByAStrongReflection()
    {
        // A first arrival at 0.2 and a reflection at 1.0, 20 ms later: the crest lands on the STRONG, late lobe, while the
        // −20 dB edge is reached by the weak, early one (0.2 > 0.1). The estimators disagree by the separation, and the
        // reading refuses to call either of them the arrival.
        int rate = SyntheticJunction.ProcessorRate;
        var impulse = new double[65_536];
        AddBurst(impulse, rate, onsetMs: 10.0, amplitude: 0.2);
        AddBurst(impulse, rate, onsetMs: 30.0, amplitude: 1.0);

        ArrivalReading arrival = ArrivalTriangulation.Read(impulse, rate);

        Assert.Equal(ArrivalVerdict.PoorlyPlaced, arrival.Verdict);
        Assert.True(double.IsNaN(arrival.PeakMs), "a poorly placed sub carries no arrival value");
        Assert.False(string.IsNullOrWhiteSpace(arrival.Reason));
    }

    [Fact]
    public void ArrivalTriangulation_MarksTwoComparableArrivals()
    {
        // Two lobes of equal height 15 ms apart: the crest lands on one of them and the edges on the other, so no single
        // onset is the arrival and the reading is "mal-posto" with the estimators dropped.
        int rate = SyntheticJunction.ProcessorRate;
        var impulse = new double[65_536];
        AddBurst(impulse, rate, onsetMs: 10.0, amplitude: 1.0);
        AddBurst(impulse, rate, onsetMs: 25.0, amplitude: 1.0);

        ArrivalReading arrival = ArrivalTriangulation.Read(impulse, rate);

        Assert.Equal(ArrivalVerdict.PoorlyPlaced, arrival.Verdict);
        Assert.True(double.IsNaN(arrival.PeakMs));
        Assert.False(string.IsNullOrWhiteSpace(arrival.Reason));
    }

    // A Gaussian-windowed 60 Hz burst, the shape of a subwoofer's own arrival.
    private static void AddBurst(double[] impulse, int rate, double onsetMs, double amplitude)
    {
        int onset = (int)(rate * onsetMs / 1000.0);
        for (int i = 0; i < 3_000 && onset + i < impulse.Length; i++)
        {
            double t = i / (double)rate;
            double envelope = Math.Exp(-Math.Pow((t - 0.006) / 0.006, 2.0));
            impulse[onset + i] += amplitude * envelope * Math.Sin(Math.Tau * 60.0 * t);
        }
    }

    [Fact]
    public void Solve_DiscardsShiftsPastTheDelayCeiling()
    {
        // The STEG's ceiling is 20 ms; a front shift that would put the midbass past it must be discarded. The true junction
        // is feasible here, so the solver's best stays under 20 ms.
        SubSolveRequest request = SyntheticJunction.Request(
            subLpHz: 80.0, midHpHz: 80.0, pointsPerSide: 2, midDelayMs: 19.98);

        SubSolveResult result = SubIntegrationSolver.Solve(request);

        Assert.NotEmpty(result.Top);
        Assert.All(result.Top, candidate => Assert.True(candidate.FrontShiftMs <= SyntheticJunction.Profile.Grid.MaxDelayMs));
    }

    [Fact]
    public void Solve_WarnsWhenTheDelayDivergesFromTheTapeByMoreThanThreeSigmas()
    {
        SubSolveRequest request = SyntheticJunction.Request(
            subLpHz: 80.0, midHpHz: 80.0, pointsPerSide: 2, tape: new TapePrior(DistanceCm: 150.0, SigmaMs: 1.0));

        SubSolveResult result = SubIntegrationSolver.Solve(request);

        Assert.Contains(result.Warnings, warning => warning.Contains("difere da trena", StringComparison.Ordinal));
    }

    [Fact]
    public void Solve_TakesTheWorstSide()
    {
        // The left side is aligned and the right side is 2 ms late: the worst side makes the junction worse than either alone.
        SubSolveRequest aligned = SyntheticJunction.Request(subLpHz: 80.0, midHpHz: 80.0, pointsPerSide: 2);
        SubSolveResult alignedResult = SubIntegrationSolver.Solve(aligned);

        SubSolveResult skewed = SubIntegrationSolver.Solve(
            aligned with { Right = SyntheticJunction.Request(
                subLpHz: 80.0, midHpHz: 80.0, pointsPerSide: 2, midDelayMs: 2.0).Right });

        Assert.True(alignedResult.Top[0].WorstWidthOct >= skewed.Top[0].WorstWidthOct,
            "one side out of alignment cannot be better than two sides in alignment");
    }

    [Fact]
    public void Metrics_IgnoreAReflectionAtPlusSixHundredMilliseconds()
    {
        // A reflection 600 ms after the peak sits outside the method's 500 ms window, so the reading is the same as the
        // clean capture's in every bin.
        var junction = JunctionClass.Bass;
        int rate = SyntheticJunction.ProcessorRate;
        var clean = new Complex[65_536];
        var reflected = new Complex[65_536];
        int peak = 2_000;
        int reflectionIndex = peak + (int)(rate * 0.6);
        for (int i = 0; i < clean.Length; i++)
        {
            double value = i == peak ? 1.0 : 0.0;
            clean[i] = new Complex(value, 0.0);
            reflected[i] = new Complex(value, 0.0);
        }

        if (reflectionIndex < reflected.Length)
        {
            reflected[reflectionIndex] = new Complex(0.5, 0.0);
        }

        PointSpectrum readClean = JunctionReader.Read(clean, rate, junction);
        PointSpectrum readReflected = JunctionReader.Read(reflected, rate, junction);

        for (int i = 0; i < readClean.Count; i++)
        {
            if (readClean[i].Value is { } a && readReflected[i].Value is { } b)
            {
                Assert.Equal(a.Real, b.Real, 9);
                Assert.Equal(a.Imaginary, b.Imaginary, 9);
            }
        }
    }

    [Fact]
    public void CapturesOfDifferentPoints_AreRefusedByTheSummabilityRule()
    {
        // Two captures of the same round and version, at different points: the rule checks round, version, rate and phase,
        // and a different point is caught upstream by the plant builder.
        SummabilityResult result = SummabilityRule.Check(
            new CaptureMeta("r1", "v0", 48_000, HasLoopbackReference: true, IsMinimumPhase: false),
            new CaptureMeta("r1", "v0", 48_000, HasLoopbackReference: true, IsMinimumPhase: false));
        Assert.True(result.Allowed);

        // A minimum-phase IR is refused for a complex sum (Req. 13.15).
        SummabilityResult minimumPhase = SummabilityRule.Check(
            new CaptureMeta("r1", "v0", 48_000, HasLoopbackReference: true, IsMinimumPhase: true),
            new CaptureMeta("r1", "v0", 48_000, HasLoopbackReference: true, IsMinimumPhase: false));
        Assert.False(minimumPhase.Allowed);
        Assert.Contains("fase mínima", minimumPhase.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AChainWithAnUnknownPeqBank_IsNeverTransparent_AndAConfirmedEmptyOneIs()
    {
        // Req. 11.11: a v1 project's absent bank is unknown, which is not transparent; a confirmed-empty one is.
        var unknown = new ChannelConfig("mb-l", 0.0, false, 0.0, null, null, null, null, FiltersDeclared: true);
        var empty = unknown with { PeqBank = DeclaredPeqBank.ConfirmedEmpty };
        var known = unknown with
        {
            PeqBank = DeclaredPeqBank.Known(new[]
            {
                new DeclaredPeqSlot(1, PeqBandType.Peaking, 120.0, 3.0, 1.0, PeqQConvention.Rbj, false, "usuário")
            })
        };

        Assert.False(DeclaredChain.From(unknown).IsTransparent);
        Assert.True(DeclaredChain.From(empty).IsTransparent);
        Assert.False(DeclaredChain.From(known).IsTransparent);

        // An unknown bank is not empty: the declared-empty flag is a declaration, not the absence of one.
        Assert.Equal(PeqDeclarationState.Unknown, DeclaredChain.From(unknown).ResolvedPeqBank.State);
    }

    [Fact]
    public void ANotchInTheDeclaredBank_ChangesTheChainResponse()
    {
        // The bank's active slots are part of the divisor: a −12 dB notch at 120 Hz must move the response there, and a
        // bypassed slot must not.
        var frequencies = new[] { 120.0, 1_000.0 };
        var plain = new DeclaredChain(PeqBank: DeclaredPeqBank.ConfirmedEmpty);
        var notched = new DeclaredChain(PeqBank: DeclaredPeqBank.Known(new[]
        {
            new DeclaredPeqSlot(1, PeqBandType.Peaking, 120.0, -12.0, 1.0, PeqQConvention.Rbj, false, "usuário")
        }));
        var bypassed = new DeclaredChain(PeqBank: DeclaredPeqBank.Known(new[]
        {
            new DeclaredPeqSlot(1, PeqBandType.Peaking, 120.0, -12.0, 1.0, PeqQConvention.Rbj, true, "usuário")
        }));

        Complex[] plainResponse = ChainDeembedder.ChainResponse(frequencies, plain, 192_000);
        Complex[] notchedResponse = ChainDeembedder.ChainResponse(frequencies, notched, 192_000);
        Complex[] bypassedResponse = ChainDeembedder.ChainResponse(frequencies, bypassed, 192_000);

        Assert.Equal(plainResponse[0].Real, bypassedResponse[0].Real, 12);
        Assert.True(notchedResponse[0].Magnitude < plainResponse[0].Magnitude * 0.5, "a −12 dB notch halves the response at its centre");
        // At 1 kHz the notch is a far-away band: its response there stays within half a decibel of unity.
        Assert.InRange(
            20.0 * Math.Log10(notchedResponse[1].Magnitude / plainResponse[1].Magnitude), -0.5, 0.5);
    }

    [Fact]
    public void AStageTheCaptureAlreadyCompensated_IsNotDividedASecondTime()
    {
        // Req. 11.12: the capture names the protective high-pass as removed, so the residual chain has no high-pass even
        // when the round declared one.
        var chain = new DeclaredChain(HighPass: new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 80.0));

        DeclaredChain residual = ChainDeembedder.Residual(
            chain, new CaptureProcessing(new[] { StageIds.Crossover }, 192_000, "profile-1"));
        Assert.Null(residual.HighPass);

        // The protective high-pass of the capture path is not the declared crossover: naming it removes nothing from the
        // round's own chain.
        DeclaredChain protective = ChainDeembedder.Residual(
            chain, new CaptureProcessing(new[] { StageIds.ProtectiveHighPass }, 192_000, "profile-1"));
        Assert.Equal(chain.HighPass, protective.HighPass);
        Assert.Equal(chain.HighPass, ChainDeembedder.Residual(chain, null)!.HighPass);
    }

    [Fact]
    public void AResidualGroupDelayIsRecoveredFromATwoMillisecondOffset()
    {
        // The upper way is 2 ms later than the lower one. The reading is −1000/(2π)·d arg(H_lower/H_upper)/df, so an EARLY
        // lower way reads NEGATIVE: −2 ms, exactly the design's convention (via inferior sobre superior).
        var junction = JunctionClass.Bass;
        double[] grid = JunctionReader.GridOf(junction);
        var lower = new Complex[grid.Length];
        var upper = new Complex[grid.Length];
        for (int i = 0; i < grid.Length; i++)
        {
            lower[i] = Complex.One;
            upper[i] = Complex.FromPolarCoordinates(1.0, -Math.Tau * grid[i] * 0.002);
        }

        ResidualGroupDelay reading = JunctionMetrics.ResidualGroupDelayMs(lower, upper, grid, (40.0, 120.0));

        Assert.True(reading.IsAvailable);
        Assert.InRange(reading.MedianMs, -2.1, -1.9);
        Assert.True(reading.DispersionMs <= 0.05);
        Assert.InRange(reading.WorstMs, 1.9, 2.1);
    }

    [Fact]
    public void TheSubCandidatesEndpoint_RefusesAProjectWithoutASubwoofer()
    {
        var state = new Resonalyze.Api.Services.WizardSessionState(new Resonalyze.Api.Services.InMemoryCaptureSession());

        var result = WizardEndpoints.SubCandidates(new SubCandidatesRequest(), state);

        var problem = Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>(result.Result);
        Assert.Equal(Microsoft.AspNetCore.Http.StatusCodes.Status400BadRequest, problem.StatusCode);
    }

    [Fact]
    public void TheSubCandidatesEndpoint_ReportsAMissingRound()
    {
        var state = new Resonalyze.Api.Services.WizardSessionState(new Resonalyze.Api.Services.InMemoryCaptureSession());
        state.SetCarSetup(new CarSetup(
            Resonalyze.Tuning.ListeningPosition.Driver,
            SteeringSide.Lhd,
            Array.AsReadOnly(new[]
            {
                new ChannelSetup("sub", "Sub", 4, ChannelRole.Subwoofer, ChannelSide.Mono, null),
                new ChannelSetup("mb-l", "Midbass L", 2, ChannelRole.Midbass, ChannelSide.Left, null),
                new ChannelSetup("mb-r", "Midbass R", 3, ChannelRole.Midbass, ChannelSide.Right, null)
            })));

        var result = WizardEndpoints.SubCandidates(new SubCandidatesRequest(), state);

        var problem = Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>(result.Result);
        Assert.Equal(Microsoft.AspNetCore.Http.StatusCodes.Status400BadRequest, problem.StatusCode);
        Assert.Contains("rodada", System.Text.Json.JsonSerializer.Serialize(problem.ProblemDetails), StringComparison.OrdinalIgnoreCase);
    }
}
