using System.Globalization;
using System.Numerics;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Verification;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Subtask 18.4 (Req. 23.1–23.3, 26.1): one example per injected mistake, all over captures the <see cref="Generators.FakeAudioBackend"/>
/// produced. Each case reports what the user typed in the applied version and what the DSP actually had; the measured sum is
/// built from the actual settings, so the difference the verification reads is exactly the difference the mistake makes.
/// </summary>
[Collection(CaptureCollection.Name)]
public sealed class VerificationExampleTests
{
    private const string Point = "p5";

    /// <summary>The second point every channel is captured at, next to the first. It is what lets a case say "the microphone
    /// was really here" while the capture still declares <see cref="Point"/>.</summary>
    private const string OtherPoint = "p3";

    private static readonly (string ChannelId, double ArrivalMs)[] Channels =
    {
        ("sub", 8.00),
        ("mb-l", 3.00),
        ("mb-r", 3.20)
    };

    /// <summary>
    /// Every channel captured raw at two points, each point with its own geometry (Req. 16.7). The points are 17 cm apart, so
    /// a channel arrives about 0.5 ms later at one than at the other — the physical difference that makes the microphone
    /// hypothesis testable at all, and the reason the same impulse must never be reused across points.
    /// </summary>
    private static async Task<IReadOnlyList<VerificationWay>> WaysAsync(double subDelay, double midbassDelay)
    {
        var ways = new List<VerificationWay>();
        foreach ((string channelId, double arrival) in Channels)
        {
            double delay = channelId == "sub" ? subDelay : midbassDelay;
            // The two points are on opposite sides of the head: a left-hand driver arrives later at the other one while the
            // subwoofer, behind the seats, barely moves. The offsets therefore differ BETWEEN channels, which is the one thing a
            // common shift cannot imitate — it is what tells "the microphone was elsewhere" apart from "another round".
            foreach ((string point, double extraMs) in new[] { (Point, 0.0), (OtherPoint, channelId == "sub" ? 0.1 : 0.9) })
            {
                (double[] impulse, int peak) = await VerificationCases.CaptureAsync(channelId, point, arrival + extraMs);
                ways.Add(new VerificationWay(channelId, point, impulse, peak, ReportedDelayMs: delay, ActualDelayMs: delay));
            }
        }

        return ways;
    }

    [Fact]
    public async Task AConsistentMeasurementIsApprovedWithNoCauses()
    {
        IReadOnlyList<VerificationWay> ways = await WaysAsync(subDelay: 0.0, midbassDelay: 1.38);
        VerificationCaseData data = VerificationCases.Build(
            ways,
            new[]
            {
                new VerificationCases.SumSpec(SumKind.SubMidbassLeft, Point, UseActual: false),
                new VerificationCases.SumSpec(SumKind.SubMidbassRight, Point, UseActual: false)
            },
            points: new[] { Point });

        VerificationReport report = VerificationService.Verify(VerificationCaseInputs.Of(data));

        Assert.True(report.Passed, Describe(report));
        Assert.Empty(report.Causes);
        Assert.All(report.Sums, sum => Assert.True(sum.MagnitudePassed));
    }

    [Fact]
    public async Task ADelayTypedTenTimesTooLargeIsRefusedWithTheTypoFirst()
    {
        // The user typed 13,8 ms where 1,38 ms was meant: the DSP enforced 13,8 ms on the midbasses, the sum measured that,
        // and the prediction assumes the reported (correct-looking) 13,8 ms too — so the mistake shows as a sum that does not
        // match the one measured with the value the sheet really carried.
        IReadOnlyList<VerificationWay> ways = (await WaysAsync(subDelay: 0.0, midbassDelay: 1.38))
            .Select(way => way.ChannelId == "sub"
                ? way
                : way with { ReportedDelayMs = VerificationCaseInputs.CorrectChannelDelayMs, ActualDelayMs = VerificationCaseInputs.MismatchedChannelDelayMs })
            .ToArray();

        VerificationCaseData data = VerificationCases.Build(
            ways,
            new[] { new VerificationCases.SumSpec(SumKind.SubMidbassLeft, Point) },
            points: new[] { Point });

        VerificationReport report = VerificationService.Verify(VerificationCaseInputs.Of(data));

        Assert.False(report.Passed, Describe(report));

        // Strictly a delay: only the timing moved, every level is where the sheet said. A gain typo would be a different
        // mistake, and accepting it here would let the search explain a delay with the wrong physics.
        CauseHypothesis first = Assert.IsType<CauseHypothesis>(report.Causes.FirstOrDefault());
        Assert.Equal(CauseKind.TypoDelay, first.Kind);
        Assert.Contains("mb-l", first.ChannelId, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnInvertedPolarityIsRefusedWithThePolarityFirst()
    {
        IReadOnlyList<VerificationWay> ways = (await WaysAsync(subDelay: 0.0, midbassDelay: 1.38))
            .Select(way => way.ChannelId == "sub" ? way with { ActualInvert = true } : way)
            .ToArray();

        VerificationCaseData data = VerificationCases.Build(
            ways,
            new[] { new VerificationCases.SumSpec(SumKind.SubMidbassLeft, Point) },
            points: new[] { Point });

        VerificationReport report = VerificationService.Verify(VerificationCaseInputs.Of(data));

        Assert.False(report.Passed, Describe(report));
        Assert.Equal(CauseKind.Polarity, report.Causes[0].Kind);
        Assert.Equal("sub", report.Causes[0].ChannelId);
    }

    [Fact]
    public async Task AGainSixDecibelsOffInPhaseIsRefusedAtSixDecibels()
    {
        // Every channel of the sum was played 6 dB louder than the sheet says, phase untouched. A uniform gain moves every bin
        // by exactly 6 dB, so the RMS magnitude difference the verdict reads must be 6,0 dB — never a signed complex ratio,
        // never a floored number, and never 0 dB "because the magnitudes agree".
        IReadOnlyList<VerificationWay> ways = (await WaysAsync(subDelay: 0.0, midbassDelay: 1.38))
            .Select(way => way with { GainDb = 6.0, ReportedGainDb = 0.0 })
            .ToArray();

        VerificationCaseData data = VerificationCases.Build(
            ways,
            new[] { new VerificationCases.SumSpec(SumKind.SubMidbassLeft, Point) },
            points: new[] { Point });

        VerificationReport report = VerificationService.Verify(VerificationCaseInputs.Of(data));

        Assert.False(report.Passed, Describe(report));
        SumBand band = Assert.Single(Assert.Single(report.Sums).Bands);
        Assert.NotNull(band.RmsErrorDb);
        Assert.Equal(6.0, band.RmsErrorDb!.Value, 1);

    }

    [Fact]
    public async Task TheCauseErrorsAreOnTheSameScaleAsTheBandError()
    {
        // A delay typed ten times too large: one sum, one band. The cause's "before" is the SAME reading the band shows and the
        // verdict decides on — one reader, one band, one scale (Req. 23.1, 23.3). An aggregate that multiplied by the bin count
        // would read ~10·log10(bins) dB higher and is exactly what this pins.
        IReadOnlyList<VerificationWay> ways = (await WaysAsync(subDelay: 0.0, midbassDelay: 1.38))
            .Select(way => way.ChannelId == "sub"
                ? way
                : way with { ReportedDelayMs = VerificationCaseInputs.CorrectChannelDelayMs, ActualDelayMs = VerificationCaseInputs.MismatchedChannelDelayMs })
            .ToArray();

        VerificationCaseData data = VerificationCases.Build(
            ways,
            new[] { new VerificationCases.SumSpec(SumKind.SubMidbassLeft, Point) },
            points: new[] { Point });

        VerificationReport report = VerificationService.Verify(VerificationCaseInputs.Of(data));

        Assert.False(report.Passed, Describe(report));
        SumBand band = Assert.Single(Assert.Single(report.Sums).Bands);
        Assert.NotNull(band.RmsErrorDb);

        CauseHypothesis primary = report.Causes[0];
        Assert.Equal(band.RmsErrorDb.Value, primary.ErrorBeforeDb, 6);
        Assert.True(primary.ErrorAfterDb >= 0.0, $"erro depois {primary.ErrorAfterDb:0.00} dB");
        Assert.True(primary.ErrorAfterDb <= primary.ErrorBeforeDb, $"erro depois {primary.ErrorAfterDb:0.00} dB");
        Assert.All(report.Causes, cause =>
        {
            Assert.Equal(primary.ErrorBeforeDb, cause.ErrorBeforeDb, 6);
            Assert.True(cause.ErrorAfterDb >= 0.0, $"{cause.Kind}: erro depois {cause.ErrorAfterDb:0.00} dB");
        });
    }

    [Fact]
    public async Task ASumFromAnotherRoundIsRefusedWithTheRoundFirst()
    {
        // The measurement was taken in a round whose loopback ran 3 ms late: every channel of the sum moved by 3 ms, which
        // changes no magnitude at all. The verification must see it through the sums' displacement, not their shape.
        IReadOnlyList<VerificationWay> ways = await WaysAsync(subDelay: 0.0, midbassDelay: 1.38);
        VerificationCaseData data = VerificationCases.Build(
            ways,
            new[] { new VerificationCases.SumSpec(SumKind.SubMidbassLeft, Point, UseActual: true, CommonShiftMs: 3.0) },
            points: new[] { Point });

        VerificationReport report = VerificationService.Verify(VerificationCaseInputs.Of(data));

        Assert.False(report.Passed, Describe(report));
        Assert.Equal(CauseKind.DifferentRound, report.Causes[0].Kind);
    }

    [Fact]
    public async Task AnExactMagnitudeMatchWithADisplacedSumStillNamesTheRoundFirst()
    {
        // The measurement is the channels' own sum delayed by a whole 1 ms, so the magnitudes read at the floor — the reading
        // the search must NOT take as "nothing to explain". A common shift leaves |Σ H·e^(−jωΔ)| = |Σ H|, so a search that
        // stopped at a zero magnitude error would pass a displaced sum and never offer the round.
        IReadOnlyList<VerificationWay> ways = await WaysAsync(subDelay: 0.0, midbassDelay: 1.38);
        VerificationCaseData data = VerificationCases.Build(
            ways,
            new[] { new VerificationCases.SumSpec(SumKind.SubMidbassLeft, Point, UseActual: true, CommonShiftMs: 1.0) },
            points: new[] { Point });

        VerificationReport report = VerificationService.Verify(VerificationCaseInputs.Of(data));

        // The floor, read from the band the verdict decides on: the magnitude error is 0,0000 dB — the measurement is the
        // prediction times a pure linear phase e^(−jωΔt), which no magnitude can see — and the sum is refused for its
        // displacement alone. This is the case the old early exit (MeanSquare > 0) swallowed whole. The reading is compared to
        // four decimals rather than bit-exactly because the measurement reaches the reader through an IFFT→FFT round-trip,
        // which leaves a ~2e-5 dB floating-point residue; the floor itself is what the assertion pins.
        SumBand band = Assert.Single(Assert.Single(report.Sums).Bands);
        Assert.NotNull(band.RmsErrorDb);
        Assert.Equal(0.0, band.RmsErrorDb!.Value, 4);
        Assert.True(band.ArrivalDifferenceMs is { } shift && Math.Abs(shift) > VerificationTolerances.ArrivalToleranceMs,
            $"a soma não está deslocada: {band.ArrivalDifferenceMs:0.000} ms");
        Assert.False(report.Passed, Describe(report));

        Assert.NotEmpty(report.Causes);
        Assert.Equal(CauseKind.DifferentRound, report.Causes[0].Kind);
    }

    [Fact]
    public void DifferentRoundRanksFirstWithExactlyZeroRmsMagnitudeError()
    {
        const double delaySeconds = 0.001;
        const string channel = "sub";
        double[] frequencies = [40, 60, 80, 100, 120, 160, 200];
        Complex[] phasors = frequencies.Select(hz =>
            Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * delaySeconds)).ToArray();
        var measured = new PointSpectrum(frequencies, Array.ConvertAll(phasors, p => (Complex?)p), VerificationCases.SampleRate);
        // Use each measured magnitude verbatim so rounding the phasor cannot introduce a level difference.
        var predicted = new PointSpectrum(frequencies,
            Array.ConvertAll(phasors, p => (Complex?)new Complex(p.Magnitude, 0.0)), VerificationCases.SampleRate);

        VerificationInputs inputs = VerificationCaseInputs.Of(VerificationCases.Build(
            [new VerificationWay(channel, Point, [1.0], 0, 0.0, 0.0)], [], [Point]));
        var chains = new Dictionary<string, ChannelChain> { [channel] = SumPredictor.ChainOf(inputs.AppliedConfig(channel)!, inputs.Profile) };
        var target = new CauseTarget(channel, [channel], Point, [JunctionClass.Bass], measured, chains);
        var plant = new ChannelPlant(channel, Point, predicted);

        (double low, double high) = VerificationTolerances.BandOf(JunctionClass.Bass);
        ErrorReading reading = VerificationErrorReader.Read(predicted, measured, low, high);
        Assert.Equal(0.0, reading.RmsErrorDb);
        Assert.Equal(1.0, reading.ArrivalDifferenceMs);

        IReadOnlyList<CauseHypothesis> causes = CauseSearch.Search(inputs, [plant], [target]);
        Assert.NotEmpty(causes);
        Assert.Equal(CauseKind.DifferentRound, causes[0].Kind);
    }

    [Fact]
    public async Task ABassPolarityInversionIsNotCreditedAsADifferentRound()
    {
        // The subwoofer was inverted, so the bass phases are turned by a CONSTANT π, not by a linear −ωτ. No common delay
        // subtracts a constant phase, so the displacement the search finds does NOT reduce the complex error consistently:
        // the round hypothesis must not be emitted at all. The answer is the inverted channel.
        IReadOnlyList<VerificationWay> ways = (await WaysAsync(subDelay: 0.0, midbassDelay: 1.38))
            .Select(way => way.ChannelId == "sub" ? way with { ActualInvert = true } : way)
            .ToArray();
        VerificationCaseData data = VerificationCases.Build(
            ways,
            new[] { new VerificationCases.SumSpec(SumKind.SubMidbassLeft, Point, UseActual: true) },
            points: new[] { Point });

        VerificationInputs inputs = VerificationCaseInputs.Of(data);
        IReadOnlyList<ChannelPlant> plants = SumPredictor.Plants(inputs, refusals: null);
        CauseTarget target = SumTarget(inputs, Point);

        IReadOnlyList<CauseHypothesis> causes = CauseSearch.Search(inputs, plants, new[] { target });

        Assert.NotEmpty(causes);
        Assert.Equal(CauseKind.Polarity, causes[0].Kind);
        Assert.Equal("sub", causes[0].ChannelId);
        Assert.DoesNotContain(causes, cause => cause.Kind == CauseKind.DifferentRound);
    }

    [Fact]
    public async Task AWholeSumInvertedIsNotCreditedAsADifferentRoundEvenWhenTheMagnitudesAgree()
    {
        // Both members were inverted, so the measured sum is the prediction times −1: every magnitude is bit-identical and the
        // magnitude gate passes with room to spare. This is the case the phase guard alone must catch — a constant π over the
        // whole band is not a linear −ωτ, so the displacement's complex credit stays far under the round's floor and no
        // different-round hypothesis is offered, even though the sums are "displaced" by the search's own reading.
        IReadOnlyList<VerificationWay> ways = (await WaysAsync(subDelay: 0.0, midbassDelay: 1.38))
            .Select(way => way with { ActualInvert = true })
            .ToArray();
        VerificationCaseData data = VerificationCases.Build(
            ways,
            new[] { new VerificationCases.SumSpec(SumKind.SubMidbassLeft, Point, UseActual: true) },
            points: new[] { Point });

        VerificationInputs inputs = VerificationCaseInputs.Of(data);
        IReadOnlyList<ChannelPlant> plants = SumPredictor.Plants(inputs, refusals: null);
        CauseTarget target = SumTarget(inputs, Point);

        (double squaredDb, int bins) = VerificationErrorReader.MagnitudeRatios(
            SumPredictor.Sum(inputs.Profile, plants, target.Chains, target.MemberChannelIds, target.PointId)!.Spectrum,
            target.Measured,
            VerificationTolerances.BandOf(JunctionClass.Bass).LowHz,
            VerificationTolerances.BandOf(JunctionClass.Bass).HighHz);
        double magnitudeDb = VerificationErrorReader.ToDb(squaredDb, bins);

        IReadOnlyList<CauseHypothesis> causes = CauseSearch.Search(inputs, plants, new[] { target });

        // The magnitude gate is passed — this is not a case the early exit could ever have hidden behind a large error.
        Assert.True(double.IsFinite(magnitudeDb), "a banda não pôde ser lida");
        Assert.True(magnitudeDb <= VerificationTolerances.ApprovalDb,
            $"o desvio de magnitude passou da barra: {magnitudeDb:0.000} dB");

        // And the phase guard alone keeps the round out.
        Assert.DoesNotContain(causes, cause => cause.Kind == CauseKind.DifferentRound);
    }

    /// <summary>The failing sum of one point, as a search target: the sub + MB left sum at <paramref name="pointId"/>, with the
    /// MEASURED impulse the round captured there — never a re-synthesis of the prediction — read on the shared grid, and the
    /// applied chains the round dialled.</summary>
    private static CauseTarget SumTarget(VerificationInputs inputs, string pointId)
    {
        CaptureDocument measuredCapture = inputs.Captures.Single(capture =>
            capture.Kind == CaptureKind.VerificationSum &&
            capture.Sum == SumKind.SubMidbassLeft &&
            string.Equals(capture.PointId, pointId, StringComparison.Ordinal));
        PointSpectrum measured = TransferReader.Read(
            Float32Base64.DecodeToDoubles(measuredCapture.ImpulseFloat32Base64),
            measuredCapture.SampleRateHz,
            TransferReader.Grid);

        IReadOnlyDictionary<string, ChannelChain> chains = new Dictionary<string, ChannelChain>(StringComparer.Ordinal)
        {
            ["sub"] = SumPredictor.ChainOf(inputs.AppliedConfig("sub")!, inputs.Profile),
            ["mb-l"] = SumPredictor.ChainOf(inputs.AppliedConfig("mb-l")!, inputs.Profile)
        };

        return new CauseTarget(
            "SubMidbassLeft",
            new[] { "sub", "mb-l" },
            pointId,
            new[] { JunctionClass.Bass },
            measured,
            chains);
    }

    [Fact]
    public async Task ASumMeasuredAtAnotherPointIsRefusedWithTheMicrophoneFirst()
    {
        // The capture says p5, but its impulse was built from the channels measured at the OTHER point: a different arrival on
        // every member, which a shared shift cannot undo.
        IReadOnlyList<VerificationWay> ways = await WaysAsync(subDelay: 0.0, midbassDelay: 1.38);
        VerificationCaseData data = VerificationCases.Build(
            ways,
            new[] { new VerificationCases.SumSpec(SumKind.SubMidbassLeft, DeclaredPointId: Point, ContentPointId: OtherPoint) },
            points: new[] { Point, OtherPoint });

        VerificationReport report = VerificationService.Verify(VerificationCaseInputs.Of(data));

        Assert.False(report.Passed, Describe(report));
        Assert.Equal(CauseKind.MicPosition, report.Causes[0].Kind);
    }

    [Fact]
    public async Task ASumWhoseSubWasNeverMeasuredIsNotExplainedByTheMicrophone()
    {
        // The round captured the midbasses at p1..p9 but never the subwoofer. A "sub + MB L" sum has no full-member prediction
        // anywhere, so the search must not fall back to summing the midbass alone: at p5 the midbass-only prediction matches the
        // measurement exactly, and a search that summed what it had would report "the microphone was at p5 — explains 100%" on
        // an error it never actually looked at.
        string[] points = { "p1", "p2", "p3", "p4", "p5", "p6", "p7", "p8", "p9" };
        var ways = new List<VerificationWay>();
        foreach (string point in points)
        {
            foreach ((string channelId, double arrival) in new[] { ("mb-l", 3.0), ("mb-r", 3.2) })
            {
                (double[] impulse, int peak) = await VerificationCases.CaptureAsync(channelId, point, arrival);
                ways.Add(new VerificationWay(channelId, point, impulse, peak, ReportedDelayMs: 1.38, ActualDelayMs: 1.38));
            }
        }

        // The subwoofer exists on the car and in the applied version — it was simply never captured at a protocol point. Its
        // one capture sits at a non-protocol point, so it yields no plant anywhere on the shared grid.
        (double[] strayImpulse, int strayPeak) = await VerificationCases.CaptureAsync("sub", "px", 8.0);
        ways.Add(new VerificationWay("sub", "px", strayImpulse, strayPeak, ReportedDelayMs: 0.0, ActualDelayMs: 0.0));

        VerificationCaseData data = VerificationCases.Build(
            ways,
            new[] { new VerificationCases.SumSpec(SumKind.SubMidbassLeft, Point, UseActual: true) },
            points: points);
        VerificationInputs inputs = VerificationCaseInputs.Of(data);
        IReadOnlyList<ChannelPlant> plants = SumPredictor.Plants(inputs, refusals: null);
        Assert.DoesNotContain(plants, plant => string.Equals(plant.ChannelId, "sub", StringComparison.Ordinal));

        // The measurement is the left midbass alone (what the DSP actually played), declared as sub + MB left.
        VerificationWay left = ways.First(way => way.PointId == Point && way.ChannelId == "mb-l");
        PointSpectrum measured = TransferReader.Read(left.Impulse, VerificationCases.SampleRate, TransferReader.Grid);

        IReadOnlyDictionary<string, ChannelChain> chains = new Dictionary<string, ChannelChain>(StringComparer.Ordinal)
        {
            ["sub"] = SumPredictor.ChainOf(inputs.AppliedConfig("sub")!, inputs.Profile),
            ["mb-l"] = SumPredictor.ChainOf(inputs.AppliedConfig("mb-l")!, inputs.Profile)
        };
        var target = new CauseTarget(
            "SubMidbassLeft",
            new[] { "mb-l", "sub" },
            Point,
            new[] { JunctionClass.Bass },
            measured,
            chains);

        IReadOnlyList<CauseHypothesis> causes = CauseSearch.Search(inputs, plants, new[] { target });

        // No complete prediction exists: nothing is explained, and above all the microphone hypothesis does not claim 100% by
        // comparing a partial sum with a measurement that happens to match it.
        Assert.DoesNotContain(causes, cause => cause.Kind == CauseKind.MicPosition);
        Assert.DoesNotContain(causes, cause => cause.ExplainedFraction >= 1.0 - 1e-9);
    }

    [Fact]
    public async Task APointWithNoComparableBinNeverWinsTheMicrophoneHypothesis()
    {
        // The round captured the sum's members at p5 and at a point OUTSIDE the reading band the sum is compared in — a point
        // whose plant reads nothing where the junction sits. A candidate point with zero comparable bins must be ignored: it
        // cannot "explain 100%" of an error it read on no bin at all.
        IReadOnlyList<VerificationWay> ways = await WaysAsync(subDelay: 0.0, midbassDelay: 1.38);
        VerificationCaseData data = VerificationCases.Build(
            ways,
            new[] { new VerificationCases.SumSpec(SumKind.SubMidbassLeft, Point, UseActual: true, CommonShiftMs: 3.0) },
            points: new[] { Point, OtherPoint });
        VerificationInputs inputs = VerificationCaseInputs.Of(data);
        IReadOnlyList<ChannelPlant> plants = SumPredictor.Plants(inputs, refusals: null);

        // A measured spectrum with no value at all in the bass band: every candidate reads zero bins against it, and the
        // search must report nothing rather than pick the "quietest" empty comparison.
        var empty = new Complex?[TransferReader.Grid.Count];
        var measured = new PointSpectrum(TransferReader.Grid, Array.AsReadOnly(empty), VerificationCases.SampleRate);

        IReadOnlyDictionary<string, ChannelChain> chains = new Dictionary<string, ChannelChain>(StringComparer.Ordinal)
        {
            ["sub"] = SumPredictor.ChainOf(inputs.AppliedConfig("sub")!, inputs.Profile),
            ["mb-l"] = SumPredictor.ChainOf(inputs.AppliedConfig("mb-l")!, inputs.Profile)
        };
        var target = new CauseTarget(
            "SubMidbassLeft",
            new[] { "mb-l", "sub" },
            Point,
            new[] { JunctionClass.Bass },
            measured,
            chains);

        IReadOnlyList<CauseHypothesis> causes = CauseSearch.Search(inputs, plants, new[] { target });

        Assert.DoesNotContain(causes, cause => cause.Kind == CauseKind.MicPosition);
        Assert.All(causes, cause => Assert.True(double.IsFinite(cause.ExplainedFraction)));
    }

    [Fact]
    public async Task TheReportKeepsTheFiveReferencesDistinct()
    {
        IReadOnlyList<VerificationWay> ways = await WaysAsync(subDelay: 0.0, midbassDelay: 1.38);
        VerificationCaseData data = VerificationCases.Build(
            ways,
            new[] { new VerificationCases.SumSpec(SumKind.SubMidbassLeft, Point, UseActual: false) },
            points: new[] { Point });

        VerificationContext context = VerificationService.Verify(VerificationCaseInputs.Of(data)).Context;

        Assert.Equal(VerificationCases.RoundId, context.RoundId);
        Assert.Equal("v0", context.RoundConfigVersionId);
        Assert.Equal("v1", context.AppliedConfigVersionId);
        Assert.NotEqual(context.RoundConfigVersionId, context.AppliedConfigVersionId);
    }

    [Fact]
    public async Task ASumByNameCarriesItsMembersAndItsGroup()
    {
        IReadOnlyList<VerificationWay> ways = await WaysAsync(subDelay: 0.0, midbassDelay: 1.38);
        VerificationCaseData data = VerificationCases.Build(
            ways,
            new[] { new VerificationCases.SumSpec(SumKind.SubMidbassLeft, Point, UseActual: false) },
            points: new[] { Point });

        VerificationReport report = VerificationService.Verify(VerificationCaseInputs.Of(data));

        SumComparison sum = Assert.Single(report.Sums);
        Assert.Equal(SumKind.SubMidbassLeft, sum.Kind);
        Assert.Equal(new[] { "mb-l", "sub" }, sum.MemberChannelIds);
        Assert.Equal(Point, sum.PointId);
    }

    [Fact]
    public void TheNumberFormattingIsPortugueseNoMatterTheMachine()
    {
        // The messages carry PtBr numbers; the machine's culture must never leak into them.
        Assert.Equal("13,80", PtBr.Number(13.8, 2));

        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            Assert.Equal("1,38", PtBr.Number(1.38, 2));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    private static string Describe(VerificationReport report) =>
        string.Join(" | ", report.Sums.SelectMany(sum => sum.Bands.Select(band =>
            $"{sum.Key}/{band.Junction}: {band.RmsErrorDb?.ToString("0.00", CultureInfo.InvariantCulture) ?? "—"} dB")))
        + " || causas: " + string.Join("; ", report.Causes.Select(cause => $"{cause.Kind} {cause.ExplainedFraction:0.00}"));
}