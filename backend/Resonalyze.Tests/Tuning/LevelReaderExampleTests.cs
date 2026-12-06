using System.Numerics;
using MathNet.Numerics.IntegralTransforms;
using Resonalyze.Dsp;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Level;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>How the level reader turns captures into the spectra the channels will have with the proposed chain (design
/// C5): one window per point, the capture's chain divided out, the proposed chain at 0 dB multiplied in.</summary>
public class LevelReaderExampleTests
{
    private const int Rate = 48_000;
    private static readonly DeviceProfile Steg = DeviceProfile.FromPreset("steg-ss-dsp12");
    private static readonly TargetCurve Flat = TargetCurve.CreateParametric(0.0, 0.0).Curve!;
    private static readonly DeclaredChain Clean = new(PeqBank: DeclaredPeqBank.ConfirmedEmpty);
    private static readonly ChannelChain Open = new(PeqBank: DeclaredPeqBank.ConfirmedEmpty);

    private static ChannelSetup Setup(string id, ChannelRole role, ChannelSide side = ChannelSide.Left) =>
        new(id, id, 1, role, side, null);

    private static FilterSetting Lr24(double hz) => new(CrossoverFilterFamily.LinkwitzRiley, 24, hz);

    private static double Db(Complex? value) => 20.0 * Math.Log10(value!.Value.Magnitude);

    /// <summary>A delta of <paramref name="amplitude"/> arriving at <paramref name="arrivalMs"/>, on a record of
    /// <paramref name="length"/> samples.</summary>
    private static double[] Delta(double arrivalMs, double amplitude = 1.0, int length = 48_000, int rate = Rate)
    {
        var impulse = new double[length];
        impulse[(int)Math.Round(arrivalMs * rate / 1000.0)] = amplitude;
        return impulse;
    }

    /// <summary>The impulse of <paramref name="response"/> delayed by <paramref name="arrivalMs"/>, by an inverse
    /// transform of its Hermitian spectrum on a 65 536-sample record.</summary>
    private static double[] Impulse(Func<double, Complex> response, double arrivalMs, int length = 65_536)
    {
        var spectrum = new Complex[length];
        spectrum[0] = new Complex(response(0.0).Real, 0.0);
        for (int bin = 1; bin <= length / 2; bin++)
        {
            double hz = bin * (double)Rate / length;
            Complex value = response(hz) * Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * arrivalMs / 1000.0);
            spectrum[bin] = bin == length / 2 ? new Complex(value.Real, 0.0) : value;
            if (bin < length / 2)
            {
                spectrum[length - bin] = Complex.Conjugate(value);
            }
        }

        Fourier.Inverse(spectrum, FourierOptions.Matlab);
        return spectrum.Select(value => value.Real).ToArray();
    }

    private static Complex FilterResponse(FilterSetting filter, double hz, bool highPass) =>
        CrossoverFilter.Response(
            highPass
                ? new CrossoverSpec(CrossoverKind.HighPass, HighPassEdge: new CrossoverEdge(filter.Family, filter.FrequencyHz, filter.SlopeDbPerOctave))
                : new CrossoverSpec(CrossoverKind.LowPass, LowPassEdge: new CrossoverEdge(filter.Family, filter.FrequencyHz, filter.SlopeDbPerOctave)),
            hz,
            Steg.Grid.ProcessorSampleRateHz);

    private static LevelCapture Capture(string channel, string point, double[] impulse, DeclaredChain? residual = null, int rate = Rate) =>
        new(channel, point, impulse, rate, residual ?? Clean);

    private static IReadOnlyList<LevelChannelInput> Read(
        ChannelSetup[] channels, LevelCapture[] captures, Dictionary<string, ChannelChain> chains, List<WizardMessage> messages) =>
        LevelReader.Read(channels, captures, chains, Steg, messages);

    [Fact]
    public void ImpulseSixDbDown_ReadsMinusSixDb_OnEveryBin()
    {
        var messages = new List<WizardMessage>();
        IReadOnlyList<LevelChannelInput> read = Read(
            [Setup("mid-l", ChannelRole.Midrange)],
            [Capture("mid-l", "p1", Delta(3.0, Math.Pow(10.0, -6.0 / 20.0)))],
            new() { ["mid-l"] = Open },
            messages);

        LevelChannelInput channel = Assert.Single(read);
        LevelSpectrum spectrum = Assert.Single(channel.Points).Spectrum;

        // 505 ms at 48 kHz zero-padded to 32 768 samples; the bins stop at the first one past 20 kHz.
        Assert.Equal(48_000.0 / 32_768.0, spectrum.BinWidthHz, 12);
        Assert.Equal((int)Math.Ceiling(20_000.0 / spectrum.BinWidthHz) + 1, spectrum.Bins.Count);
        Assert.Null(spectrum.Bins[0]);
        Assert.All(spectrum.Bins.Skip(1), bin => Assert.InRange(Db(bin), -6.0 - 1e-9, -6.0 + 1e-9));
        ChannelLevelReading level = LevelPlanner.MeasureLevel(channel, Flat, new LevelPlanOptions());
        Assert.InRange(level.EnergyLevelDb!.Value, -6.1, -5.9);
        Assert.Empty(messages);
    }

    [Fact]
    public void TwoEqualDriversAlignedByTheProposedDelay_SumSixDbUp_AndInvertedTheyCancel()
    {
        ChannelSetup[] channels = [Setup("mid-l", ChannelRole.Midrange), Setup("tw-l", ChannelRole.Tweeter)];

        // The mid arrives 0.5 ms before the tweeter; the proposed chain delays it by those 0.5 ms.
        LevelCapture[] captures = [Capture("mid-l", "p1", Delta(3.0)), Capture("tw-l", "p1", Delta(3.5))];
        var messages = new List<WizardMessage>();
        IReadOnlyList<LevelChannelInput> aligned = Read(channels, captures,
            new() { ["mid-l"] = Open with { DelayMs = 0.5 }, ["tw-l"] = Open }, messages);
        IReadOnlyList<LevelChannelInput> inverted = Read(channels, captures,
            new() { ["mid-l"] = Open with { DelayMs = 0.5 }, ["tw-l"] = Open with { Invert = true } }, messages);

        IReadOnlyList<Complex?> mid = aligned[0].Points[0].Spectrum.Bins;
        IReadOnlyList<Complex?> tweeter = aligned[1].Points[0].Spectrum.Bins;
        IReadOnlyList<Complex?> flipped = inverted[1].Points[0].Spectrum.Bins;
        for (int k = 1; k < mid.Count; k++)
        {
            Assert.InRange(Db(mid[k] + tweeter[k]), 6.0206 - 1e-4, 6.0206 + 1e-4);
            Assert.True((mid[k]!.Value + flipped[k]!.Value).Magnitude < 0.01, $"bin {k} did not cancel");
        }

        Assert.Empty(messages);
    }

    [Fact]
    public void CaptureTakenThroughALr24HighPass_GivesTheFlatPlant_AndNoPlantBelowTheFloor()
    {
        FilterSetting highPass = Lr24(80.0);
        double[] impulse = Impulse(hz => FilterResponse(highPass, hz, highPass: true), 3.0);
        var messages = new List<WizardMessage>();

        LevelChannelInput channel = Assert.Single(Read(
            [Setup("mb-l", ChannelRole.Midbass)],
            [Capture("mb-l", "p1", impulse, Clean with { HighPass = highPass })],
            new() { ["mb-l"] = Open },
            messages));

        LevelSpectrum spectrum = Assert.Single(channel.Points).Spectrum;
        for (int k = 1; k < spectrum.Bins.Count; k++)
        {
            double hz = k * spectrum.BinWidthHz;
            bool belowFloor = FilterResponse(highPass, hz, highPass: true).Magnitude < 0.01;
            Assert.Equal(belowFloor, spectrum.Bins[k] is null);
            if (hz >= 40.0)
            {
                Assert.InRange(Db(spectrum.Bins[k]), -0.1, 0.1);
            }
        }

        // The floor of an LR24 at 80 Hz is about 25 Hz: |H| = x⁴ / (1 + x⁴) = 0.01.
        Assert.Null(spectrum.Bins[(int)(24.0 / spectrum.BinWidthHz)]);
        Assert.NotNull(spectrum.Bins[(int)Math.Ceiling(27.0 / spectrum.BinWidthHz)]);
        Assert.Empty(messages);
    }

    [Fact]
    public void ProposedGain_IsLeftToThePlanner_AndReportedAsTheCurrentGain()
    {
        ChannelSetup[] channels = [Setup("mid-l", ChannelRole.Midrange)];
        LevelCapture[] captures = [Capture("mid-l", "p1", Impulse(hz => FilterResponse(Lr24(300.0), hz, highPass: true), 2.0))];
        ChannelChain chain = Open with { HighPass = Lr24(300.0), LowPass = Lr24(3_000.0) };

        LevelChannelInput atZero = Assert.Single(Read(channels, captures, new() { ["mid-l"] = chain }, []));
        LevelChannelInput atMinusEight = Assert.Single(Read(channels, captures, new() { ["mid-l"] = chain with { GainDb = -8.0 } }, []));

        Assert.Equal(atZero.Points[0].Spectrum.Bins, atMinusEight.Points[0].Spectrum.Bins);
        Assert.Equal(0.0, atZero.CurrentGainDb);
        Assert.Equal(-8.0, atMinusEight.CurrentGainDb);
        Assert.Equal(Lr24(300.0), atMinusEight.HighPass);
        Assert.Equal(Lr24(3_000.0), atMinusEight.LowPass);
    }

    [Fact]
    public void TweeterFilteredAwayAtFiftyHertz_ReadsNothingThere_SoTheSystemKeepsItsData()
    {
        var protective = new FilterSetting(CrossoverFilterFamily.Butterworth, 12, 2_000.0);
        ChannelSetup[] channels = [Setup("mid-l", ChannelRole.Midrange), Setup("tw-l", ChannelRole.Tweeter)];
        LevelCapture[] captures =
        [
            Capture("mid-l", "p1", Delta(3.0)),
            Capture("tw-l", "p1", Impulse(hz => FilterResponse(protective, hz, highPass: true), 3.0),
                Clean with { HighPass = protective }),
        ];
        var chains = new Dictionary<string, ChannelChain>
        {
            ["mid-l"] = Open with { LowPass = Lr24(3_000.0) },
            ["tw-l"] = Open with { HighPass = Lr24(3_000.0) },
        };
        var unfiltered = new Dictionary<string, ChannelChain>(chains) { ["tw-l"] = Open };
        var gains = new Dictionary<string, double> { ["mid-l"] = 0.0, ["tw-l"] = 0.0 };

        IReadOnlyList<LevelChannelInput> read = Read(channels, captures, chains, []);
        IReadOnlyList<LevelChannelInput> readOpen = Read(channels, captures, unfiltered, []);
        IReadOnlyList<double?> system = ResidualDeviation.SystemBands(read, gains, Flat, new LevelPlanOptions(), []);
        IReadOnlyList<double?> systemOpen = ResidualDeviation.SystemBands(readOpen, gains, Flat, new LevelPlanOptions(), []);

        // At 50 Hz the capture's 2 kHz high-pass is 64 dB down, so the tweeter has no plant there. Its proposed LR24 at 3 kHz
        // is far below −40 dB, so it carries nothing: 0, and the 50 Hz band of the system is the midrange's alone.
        int fifty = (int)Math.Round(50.0 / read[1].Points[0].Spectrum.BinWidthHz);
        Assert.Equal(Complex.Zero, read[1].Points[0].Spectrum.Bins[fifty]);
        Assert.NotNull(system[4]);
        Assert.Null(readOpen[1].Points[0].Spectrum.Bins[fifty]);
        Assert.Null(systemOpen[4]);
    }

    [Fact]
    public void EachRefusal_IsSaidWithItsCode_AndOnlyTheRefusedCapturesAreLost()
    {
        double[] nan = Delta(3.0);
        nan[10] = double.NaN;
        ChannelSetup[] channels =
        [
            Setup("mb-l", ChannelRole.Midbass), Setup("mid-l", ChannelRole.Midrange), Setup("mid-r", ChannelRole.Midrange, ChannelSide.Right),
            Setup("sub", ChannelRole.Subwoofer, ChannelSide.Mono), Setup("tw-l", ChannelRole.Tweeter),
        ];
        LevelCapture[] captures =
        [
            Capture("mb-l", "p1", Delta(3.0)),
            Capture("mid-l", "p1", Delta(3.0)),
            Capture("mid-l", "p2", nan),
            Capture("mid-l", "p3", new double[4_800]),
            Capture("mid-l", "p4", []),
            Capture("mid-l", "p5", Delta(3.0), rate: 0),
            Capture("mid-l", "p6", Delta(3.0, length: 44_100, rate: 44_100), rate: 44_100),
            Capture("mid-l", "p7", Delta(3.0), Clean with { PeqBank = null }),
            Capture("mid-r", "p1", Delta(3.0)),
            Capture("sub", "p1", Delta(3.0)),
            Capture("tw-l", "p1", Delta(3.0)),
        ];
        var chains = new Dictionary<string, ChannelChain>
        {
            ["mid-l"] = Open,
            ["mid-r"] = Open,
            ["sub"] = Open with { PeqBank = null },
            ["tw-l"] = Open,
        };
        var messages = new List<WizardMessage>();

        IReadOnlyList<LevelChannelInput> read = Read(channels, captures, chains, messages);

        Assert.Equal(["mb-l", "mid-l", "mid-r", "sub", "tw-l"], read.Select(c => c.ChannelId));
        Assert.Empty(read[0].Points);
        Assert.Equal(["p1"], read[1].Points.Select(p => p.PointId));
        Assert.Empty(read[3].Points);
        Assert.Single(read[4].Points);
        Assert.All(messages, m => Assert.Equal(WizardMessageSeverity.Warning, m.Severity));
        Assert.Equal(
            [
                LevelCodes.NoChain, LevelCodes.PeqUnknown,
                LevelCodes.InvalidImpulse, LevelCodes.InvalidImpulse, LevelCodes.InvalidImpulse, LevelCodes.InvalidImpulse,
                LevelCodes.PeqUnknown, LevelCodes.RateMismatch,
            ],
            messages.Select(m => m.Code));
        Assert.Equal("PEQ_UNKNOWN", LevelCodes.PeqUnknown);
        Assert.Contains("mb-l", messages[0].Message);
        Assert.Contains("canal sub", messages[1].Message);
        Assert.Contains("banco PEQ não foi declarado", messages[1].Message);
        Assert.Equal(["p2", "p3", "p4", "p5"], messages.Skip(2).Take(4).Select(m => m.Message.Split(' ')[2]));
        Assert.Contains("captura p7 do canal mid-l", messages[6].Message);
        Assert.Contains("44100 Hz", messages[7].Message);
        Assert.Contains("48000 Hz", messages[7].Message);
    }

    [Fact]
    public void RotationTheProfilesLawCannotRealize_IsAChainThatCannotBeSimulated()
    {
        // A first-order all-pass cannot deliver 180°, so a chain that dials it, proposed or active in the capture, cannot be
        // predicted: it is refused, and not simulated as if it did not rotate (Req. 12.7).
        DeviceProfile firstOrder = Steg.WithFingerprint(
            DeviceFactKeys.RotationLaw,
            new RotationLawFact(RotationLawKind.AllPassAtReference, 1, 1.0, RotationReference.ChannelCrossover, null),
            new FitError(0.1, 0.2, 1.0, 2.0));
        ChannelSetup[] channels = [Setup("mid-l", ChannelRole.Midrange), Setup("mid-r", ChannelRole.Midrange, ChannelSide.Right)];
        LevelCapture[] captures =
        [
            Capture("mid-l", "p1", Delta(3.0)),
            Capture("mid-r", "p1", Delta(3.0), Clean with { RotationDegrees = 180.0, RotationReferenceHz = 1_000.0 }),
        ];
        var chains = new Dictionary<string, ChannelChain>
        {
            ["mid-l"] = Open with { RotationDegrees = 180.0, RotationReferenceHz = 1_000.0 },
            ["mid-r"] = Open,
        };
        var messages = new List<WizardMessage>();

        IReadOnlyList<LevelChannelInput> read = LevelReader.Read(channels, captures, chains, firstOrder, messages);

        Assert.All(read, channel => Assert.Empty(channel.Points));
        Assert.Equal([LevelCodes.ChainUnsimulable, LevelCodes.ChainUnsimulable], messages.Select(m => m.Code));
        Assert.Contains("proposta para o canal mid-l", messages[0].Message);
        Assert.Contains("captura p1 do canal mid-r", messages[1].Message);
        Assert.All(messages, m => Assert.Contains("rotação de 180°", m.Message));
    }

    [Fact]
    public void RearFill_IsNotRead_AndNeedsNoChain()
    {
        var messages = new List<WizardMessage>();

        IReadOnlyList<LevelChannelInput> read = Read(
            [Setup("rear-l", ChannelRole.Rear), Setup("mid-l", ChannelRole.Midrange)],
            [Capture("rear-l", "p1", Delta(18.0)), Capture("mid-l", "p1", Delta(3.0))],
            new() { ["mid-l"] = Open },
            messages);

        Assert.Equal(["mid-l", "rear-l"], read.Select(c => c.ChannelId));
        Assert.Empty(read[1].Points);
        Assert.Single(read[0].Points);
        Assert.Empty(messages);
    }

    [Fact]
    public void LateChannel_IsReadThroughThePointsOwnWindow_SoItsArrivalStaysInItsPhase()
    {
        // The same delta 2 ms later at one point reads the same magnitude and a phase 2 ms behind, bin by bin.
        IReadOnlyList<LevelChannelInput> read = Read(
            [Setup("mid-l", ChannelRole.Midrange), Setup("mb-l", ChannelRole.Midbass)],
            [Capture("mid-l", "p1", Delta(3.0)), Capture("mb-l", "p1", Delta(5.0))],
            new() { ["mid-l"] = Open, ["mb-l"] = Open },
            []);

        LevelSpectrum early = read[1].Points[0].Spectrum;
        LevelSpectrum late = read[0].Points[0].Spectrum;
        foreach (int k in new[] { 7, 70, 700, 7_000 })
        {
            Complex ratio = late.Bins[k]!.Value / early.Bins[k]!.Value;
            Complex expected = Complex.FromPolarCoordinates(1.0, -Math.Tau * k * early.BinWidthHz * 0.002);
            Assert.InRange((ratio - expected).Magnitude, 0.0, 1e-9);
        }
    }

    [Fact]
    public void ProgrammingErrors_AreRefusedLoudly()
    {
        ChannelSetup mid = Setup("mid-l", ChannelRole.Midrange);
        LevelCapture capture = Capture("mid-l", "p1", Delta(3.0));
        var chains = new Dictionary<string, ChannelChain> { ["mid-l"] = Open };

        Assert.Throws<ArgumentException>(() => Read([mid, mid], [capture], chains, []));
        Assert.Throws<ArgumentException>(() => Read([mid], [capture, capture], chains, []));
        Assert.Throws<ArgumentException>(() => Read([mid], [capture with { ChannelId = "tw-l" }], chains, []));
        Assert.Throws<ArgumentException>(() => Read([mid], [capture with { Impulse = null! }], chains, []));
        Assert.Throws<ArgumentException>(() => Read([mid], [capture with { PointId = " " }], chains, []));
        Assert.Throws<ArgumentNullException>(() => LevelReader.Read([mid], [capture], chains, null!, []));
    }
}
