using System.Numerics;
using MathNet.Numerics.IntegralTransforms;
using Resonalyze.Dsp;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// One example of every refusal and warning the quality gate and the capture protocol produce (Req. 10.2–10.9, 10.13,
/// 11.5, 11.7, 11.8, 26.3): the message of each, the status of each, and the boundary that decides them.
/// </summary>
public sealed class QualityExampleTests
{
    private const int SampleRate = 48_000;

    private static readonly DriverBand Band = DriverBand.Midbass;

    private static QualityMeasurementCase Healthy() => new(
        HasLoopback: true,
        LoopbackPeakDbfs: -12.0,
        MicPeakDbfs: -18.0,
        Clipping: false,
        SnrDb: 45.0,
        CoherenceMedian: 0.97,
        DriftMs: 0.004,
        FiltersDeclared: true);

    private static QualityVerdict Verdict(QualityMeasurementCase sample) =>
        QualityGates.Evaluate(sample.ToMeasurements(), Band);

    private static QualityCheck Check(QualityMeasurementCase sample, string code) =>
        Verdict(sample).Checks.Single(check => check.Code == code);

    [Fact]
    public void HealthyCapturePassesEveryCheck()
    {
        QualityVerdict verdict = Verdict(Healthy());

        Assert.Equal(CheckStatus.Passed, verdict.Overall);
        Assert.Equal(QualityGates.Codes, verdict.Checks.Select(check => check.Code).ToArray());
        Assert.All(verdict.Checks, check => Assert.Equal(CheckStatus.Passed, check.Status));
    }

    [Fact]
    public void TheAbsolutePolarityOfAReversedCaptureIsNegative_AndDoesNotFailIt()
    {
        // A driver whose first lobe points the wrong way: the polarity estimate reads it from the first lobe, not from
        // the global extremum (Req. 10.12).
        var reversed = new double[4_096];
        reversed[200] = -1.0;
        reversed[201] = -0.6;
        reversed[199] = -0.6;

        var evidence = new CaptureEvidence(reversed, SampleRate, null, -18.0, -12.0, true, false, 200.0, 800.0);
        QualityVerdict verdict = QualityGates.Evaluate(evidence, new GateContext(Band, null, FiltersDeclared: true));

        QualityCheck polarity = verdict.Checks[^1];
        Assert.Equal("POLARITY_ABSOLUTE", polarity.Code);
        Assert.Equal(-1.0, polarity.Value);
        Assert.Equal(CheckStatus.Passed, polarity.Status);
        Assert.Equal(CheckStatus.Passed, verdict.Overall);
    }

    [Fact]
    public void WeakLoopbackFails_AndSoDoesAnAbsentOne()
    {
        QualityCheck weak = Check(Healthy() with { LoopbackPeakDbfs = -46.0 }, QualityGates.LoopbackCode);
        Assert.Equal(CheckStatus.Failed, weak.Status);
        Assert.Contains("verifique o cabo", weak.Message);
        Assert.Equal(QualityGates.LoopbackMinimumDbfs, weak.Limit);

        // Exactly at the limit the capture passes: the refusal is for below it (Req. 10.2).
        Assert.Equal(CheckStatus.Passed,
            Check(Healthy() with { LoopbackPeakDbfs = -45.0 }, QualityGates.LoopbackCode).Status);

        QualityCheck absent = Check(Healthy() with { HasLoopback = false }, QualityGates.LoopbackCode);
        Assert.Equal(CheckStatus.Failed, absent.Status);
        Assert.Contains("sem referência de Loopback", absent.Message);
    }

    [Fact]
    public void ClippingFailsEitherByPeakOrByTheBackendFlag()
    {
        QualityCheck byPeak = Check(Healthy() with { MicPeakDbfs = -0.1 }, QualityGates.ClippingCode);
        Assert.Equal(CheckStatus.Failed, byPeak.Status);
        Assert.Contains("Clipping", byPeak.Message);

        QualityCheck reported = Check(Healthy() with { Clipping = true }, QualityGates.ClippingCode);
        Assert.Equal(CheckStatus.Failed, reported.Status);
        Assert.Contains("informou clipping", reported.Message);

        Assert.Equal(CheckStatus.Passed,
            Check(Healthy() with { MicPeakDbfs = -0.2 }, QualityGates.ClippingCode).Status);
    }

    [Fact]
    public void SignalToNoiseFailsBelow20AndWarnsUpTo30()
    {
        QualityCheck failed = Check(Healthy() with { SnrDb = 19.99 }, QualityGates.SignalToNoiseCode);
        Assert.Equal(CheckStatus.Failed, failed.Status);
        Assert.Contains("abaixo de 20", failed.Message);

        QualityCheck warned = Check(Healthy() with { SnrDb = 25.0 }, QualityGates.SignalToNoiseCode);
        Assert.Equal(CheckStatus.Warning, warned.Status);
        Assert.Contains("pouca folga", warned.Message);

        Assert.Equal(CheckStatus.Passed,
            Check(Healthy() with { SnrDb = 30.0 }, QualityGates.SignalToNoiseCode).Status);
    }

    [Fact]
    public void CoherenceFailsBelow08_AndIsNotEvaluatedWithoutIt()
    {
        QualityCheck failed = Check(Healthy() with { CoherenceMedian = 0.79 }, QualityGates.CoherenceCode);
        Assert.Equal(CheckStatus.Failed, failed.Status);

        QualityCheck missing = Check(Healthy() with { CoherenceMedian = null }, QualityGates.CoherenceCode);
        Assert.Equal(CheckStatus.NotEvaluated, missing.Status);
        Assert.Contains("REW", missing.Message);

        // A capture whose only missing check is coherence still passes overall (Req. 10.7).
        Assert.Equal(CheckStatus.Passed,
            Verdict(Healthy() with { CoherenceMedian = null }).Overall);
    }

    [Fact]
    public void DriftFailsAbove005_AndWarnsFrom002()
    {
        QualityCheck failed = Check(Healthy() with { DriftMs = 0.051 }, QualityGates.DriftCode);
        Assert.Equal(CheckStatus.Failed, failed.Status);

        QualityCheck warned = Check(Healthy() with { DriftMs = 0.03 }, QualityGates.DriftCode);
        Assert.Equal(CheckStatus.Warning, warned.Status);

        Assert.Equal(CheckStatus.Passed,
            Check(Healthy() with { DriftMs = -0.019 }, QualityGates.DriftCode).Status);
    }

    [Fact]
    public void UndeclaredFiltersFailWithTheExactMessage()
    {
        QualityCheck check = Check(Healthy() with { FiltersDeclared = false }, QualityGates.FiltersDeclaredCode);
        Assert.Equal(CheckStatus.Failed, check.Status);
        Assert.Equal("Declare os filtros ativos no DSP durante esta captura.", check.Message);
        Assert.Equal(CheckStatus.NotEvaluated,
            Check(Healthy() with { FiltersDeclared = null }, QualityGates.FiltersDeclaredCode).Status);
    }

    [Fact]
    public void OverallIsTheWorstEvaluatedCheck()
    {
        QualityVerdict verdict = Verdict(Healthy() with { SnrDb = 25.0, CoherenceMedian = null, DriftMs = 0.03 });
        Assert.Equal(CheckStatus.Warning, verdict.Overall);

        QualityVerdict failed = Verdict(Healthy() with { SnrDb = 25.0, LoopbackPeakDbfs = -50.0 });
        Assert.Equal(CheckStatus.Failed, failed.Overall);

        // A capture nobody could evaluate is not evaluated, not failed; a capture without a loopback is failed
        // outright, because t = 0 is not absolute (Req. 10.2).
        QualityVerdict unread = QualityGates.Evaluate(
            new CaptureMeasurements(true, null, null, null, null, null, null, null), Band);
        Assert.Equal(CheckStatus.NotEvaluated, unread.Overall);

        QualityVerdict noLoopback = QualityGates.Evaluate(
            new CaptureMeasurements(false, null, null, null, null, null, null, null), Band);
        Assert.Equal(CheckStatus.Failed, noLoopback.Overall);
    }

    [Fact]
    public void MealyRepetitionsAreReadFromTheImpulseItself()
    {
        // The repetitions differ by a known time shift: the drift check reads it back from the band-limited correlation,
        // and the gate refuses above 0.05 ms while warning from 0.02 ms (Req. 10.8, 10.9).
        double[] first = BandLimitedImpulse(arrivalMs: 4.0, band: Band, sampleRate: SampleRate);
        double[] late = BandLimitedImpulse(arrivalMs: 4.06, band: Band, sampleRate: SampleRate);
        double[] slightlyLate = BandLimitedImpulse(arrivalMs: 4.03, band: Band, sampleRate: SampleRate);

        var evidence = new CaptureEvidence(late, SampleRate, null, -18.0, -12.0, true, false, 200.0, 800.0);
        QualityVerdict failed = QualityGates.Evaluate(evidence, new GateContext(Band, first, FiltersDeclared: true));
        QualityCheck drift = failed.Checks.Single(check => check.Code == QualityGates.DriftCode);
        Assert.Equal(CheckStatus.Failed, drift.Status);
        Assert.InRange(drift.Value!.Value, 0.055, 0.065);

        var warnEvidence = new CaptureEvidence(slightlyLate, SampleRate, null, -18.0, -12.0, true, false, 200.0, 800.0);
        QualityCheck warned = QualityGates
            .Evaluate(warnEvidence, new GateContext(Band, first, FiltersDeclared: true))
            .Checks.Single(check => check.Code == QualityGates.DriftCode);
        Assert.Equal(CheckStatus.Warning, warned.Status);
        Assert.InRange(warned.Value!.Value, 0.025, 0.035);
    }

    [Fact]
    public void SignalToNoiseIsReadInTheDriverBand()
    {
        // A midbass capture with a wide-band noise floor: the direct window holds the driver's energy against quiet.
        double[] quiet = BandLimitedImpulse(arrivalMs: 4.0, band: Band, sampleRate: SampleRate, noiseAmplitude: 1e-6);
        var evidence = new CaptureEvidence(quiet, SampleRate, null, -18.0, -12.0, true, false, 200.0, 800.0);
        QualityCheck snr = QualityGates
            .Evaluate(evidence, new GateContext(Band, null, FiltersDeclared: true))
            .Checks.Single(check => check.Code == QualityGates.SignalToNoiseCode);
        Assert.Equal(CheckStatus.Passed, snr.Status);
        Assert.True(snr.Value > 30.0);
    }

    [Fact]
    public void DeclaredChainIsRemovedFromTheCapture()
    {
        // A capture of H·D, where D is a Butterworth high-pass the DSP was running: dividing D out gives H back
        // bin for bin (Req. 11.6).
        var frequencies = new double[32];
        for (int i = 0; i < frequencies.Length; i++)
        {
            frequencies[i] = 40.0 * Math.Pow(1.15, i);
        }

        var chain = new DeclaredChain(HighPass: new FilterSetting(CrossoverFilterFamily.Butterworth, 24, 80.0));
        Complex[] d = ChainDeembedder.ChainResponse(frequencies, chain, 192_000);
        var capture = new Complex[frequencies.Length];
        var plant = new Complex[frequencies.Length];
        for (int i = 0; i < frequencies.Length; i++)
        {
            plant[i] = Complex.FromPolarCoordinates(0.5, -0.3);
            capture[i] = plant[i] * d[i];
        }

        DeembedResult result = ChainDeembedder.Deembed(capture, frequencies, chain, 192_000);
        for (int i = 0; i < frequencies.Length; i++)
        {
            if (result.Plant[i] is { } value && d[i].Magnitude >= Math.Pow(10.0, ChainDeembedder.FloorDb / 20.0))
            {
                double relative = (value - plant[i]).Magnitude / plant[i].Magnitude;
                Assert.True(relative <= 1e-9, $"bin {i} at {frequencies[i]:0} Hz drifted by {relative}");
            }
        }
    }

    [Fact]
    public void BinsWhereTheChainIsAlmostNothingAreNull()
    {
        var frequencies = new[] { 10.0, 20.0, 40.0, 1_000.0 };
        var chain = new DeclaredChain(HighPass: new FilterSetting(CrossoverFilterFamily.Butterworth, 48, 1_000.0));
        var spectrum = new Complex[4];
        for (int i = 0; i < spectrum.Length; i++)
        {
            spectrum[i] = Complex.One;
        }

        DeembedResult result = ChainDeembedder.Deembed(spectrum, frequencies, chain, 192_000);

        // 48 dB/oct at 1 kHz is about −240 dB at 10 Hz: past the floor, so the bin is null rather than divided.
        Assert.Null(result.Plant[0]);
        Assert.NotNull(result.Plant[3]);
        Assert.False(result.IsComplete);

        // Exactly −40 dB stays intact (Req. 11.6: only |D| < −40 dB becomes null).
        DeembedResult atFloor = ChainDeembedder.Deembed(
            [Complex.One], [1_000.0], new DeclaredChain(GainDb: -40.0), 192_000);
        Assert.NotNull(atFloor.Plant[0]);
        Assert.True(atFloor.IsComplete);

        DeembedResult belowFloor = ChainDeembedder.Deembed(
            [Complex.One], [1_000.0], new DeclaredChain(GainDb: -40.1), 192_000);
        Assert.Null(belowFloor.Plant[0]);
    }

    [Fact]
    public void ExactlyMinus40DbWithAUnitModulusFactorKeepsTheBin_REGRESSION()
    {
        // −40 dB is 0.01, and the product of two unit-modulus factors can round to 0.9999999999999998: 0.01 × that is
        // 0.009999999999999998, just below the floor. A delay and a phase rotation are exactly such factors, so deciding the
        // floor on the full complex response drops the bin the contract keeps.
        var chain = new DeclaredChain(GainDb: -40.0, DelayMs: 12.0);
        var frequencies = new[]
        {
            1_000.0, 1_123.4567, 1_337.0, 1_550.987, 1_800.0, 2_000.0, 2_345.678, 2_500.0
        };
        var spectrum = new Complex[frequencies.Length];
        for (int i = 0; i < spectrum.Length; i++)
        {
            spectrum[i] = Complex.One;
        }

        DeembedResult result = ChainDeembedder.Deembed(spectrum, frequencies, chain, 192_000);

        foreach (Complex? value in result.Plant)
        {
            Assert.NotNull(value);
        }

        Assert.True(result.IsComplete);

        // The divisor is still the full complex response, delay included, so H / D puts every plane wave back at
        // e^(+j2πf·0.012): 100 (unity over −40 dB) with the delay's phase undone.
        for (int i = 0; i < frequencies.Length; i++)
        {
            Complex divisor = result.Chain[i];
            double delayPhase = -2.0 * Math.PI * frequencies[i] * 0.012;
            Assert.InRange(divisor.Magnitude, 0.0099, 0.0101);

            // Phases are compared by rotation, so the wrap at ±π does not matter: the divisor turns by the delay's angle.
            Complex rotation = Complex.FromPolarCoordinates(1.0, -delayPhase);
            Assert.InRange((divisor * rotation - divisor.Magnitude).Magnitude, 0.0, 1e-12);

            // With a flat capture, H / D is 100 (unity over −40 dB) turned the other way by the same angle, so undoing the
            // delay's rotation brings it back to 100.
            Complex plant = result.Plant[i]!.Value;
            Assert.InRange(plant.Magnitude, 99.9, 100.1);
            Assert.InRange((plant * Complex.Conjugate(rotation) - new Complex(100.0, 0.0)).Magnitude / 100.0,
                0.0, 1e-9);
        }
    }

    [Fact]
    public void ForgottenButterworthAt20HzWarnsWithTheExactMessage()
    {
        // A Butterworth of 24 dB/oct at 20 Hz, undeclared: about 20 dB/octave between 12 and 20 Hz.
        IReadOnlyList<CurveValue> magnitude = SubMagnitude(
            cabinGainDb: 6.0,
            subsonic: new FilterSetting(CrossoverFilterFamily.Butterworth, 24, 20.0));

        QualityCheck check = ForgottenSubsonicDetector.Check(magnitude, DeclaredChain.Transparent, lowestMeasuredHz: 10.0);

        Assert.Equal(CheckStatus.Warning, check.Status);
        Assert.StartsWith("Possível subsônico ativo e não declarado: confira o DSP e declare o filtro.", check.Message);
        Assert.True(check.Value > ForgottenSubsonicDetector.WarningSlopeDbPerOctave);
    }

    [Fact]
    public void ADeclaredSubsonicPassesEvenWhenSteep()
    {
        var setting = new FilterSetting(CrossoverFilterFamily.Butterworth, 24, 20.0);
        IReadOnlyList<CurveValue> magnitude = SubMagnitude(cabinGainDb: 6.0, subsonic: setting);

        QualityCheck check = ForgottenSubsonicDetector.Check(
            magnitude, new DeclaredChain(HighPass: setting), lowestMeasuredHz: 10.0);

        Assert.Equal(CheckStatus.Passed, check.Status);
    }

    [Fact]
    public void ASealedSubwooferWithoutSubsonicDoesNotWarn()
    {
        IReadOnlyList<CurveValue> magnitude = SubMagnitude(cabinGainDb: 6.0, subsonic: null);

        QualityCheck check = ForgottenSubsonicDetector.Check(magnitude, DeclaredChain.Transparent, lowestMeasuredHz: 10.0);

        Assert.Equal(CheckStatus.Passed, check.Status);
        Assert.InRange(check.Value!.Value, -2.0, 6.0);
    }

    [Fact]
    public void ASubwooferMeasuredFromAbove12HzIsNotEvaluated()
    {
        IReadOnlyList<CurveValue> magnitude = SubMagnitude(
            cabinGainDb: 6.0, subsonic: new FilterSetting(CrossoverFilterFamily.Butterworth, 24, 20.0));

        QualityCheck check = ForgottenSubsonicDetector.Check(magnitude, DeclaredChain.Transparent, lowestMeasuredHz: 15.0);

        Assert.Equal(CheckStatus.NotEvaluated, check.Status);
        Assert.Contains("varredura a partir de 10 Hz", check.Message);
    }

    [Fact]
    public void OppositePolaritiesWarnWithTheWiringMessage()
    {
        QualityCheck check = PolarityCheck.PairCheck(
            PolarityEstimate.Positive, PolarityEstimate.Negative, confidenceLeft: 0.9, confidenceRight: 0.9);

        Assert.Equal(CheckStatus.Warning, check.Status);
        Assert.StartsWith("Polaridade L/R divergente: verifique a fiação.", check.Message);

        Assert.Equal(CheckStatus.NotEvaluated, PolarityCheck.PairCheck(
            PolarityEstimate.Positive, PolarityEstimate.Negative, 0.9, 0.1).Status);
        Assert.Equal(CheckStatus.Passed, PolarityCheck.PairCheck(
            PolarityEstimate.Negative, PolarityEstimate.Negative, 0.9, 0.9).Status);
    }

    [Fact]
    public void SummabilityNamesEachFailedCondition()
    {
        CaptureMeta good = new("r1", "v0", 48_000, HasLoopbackReference: true, IsMinimumPhase: false);

        Assert.True(SummabilityRule.Check(good, good with { }).Allowed);

        SummabilityResult round = SummabilityRule.Check(good, good with { RoundId = "r2" });
        Assert.Equal(SumCondition.Round, round.FailedCondition);
        Assert.Contains("rodadas diferentes", round.Message);

        SummabilityResult version = SummabilityRule.Check(good, good with { ConfigVersionId = "v1" });
        Assert.Equal(SumCondition.ConfigVersion, version.FailedCondition);

        SummabilityResult rate = SummabilityRule.Check(good, good with { SampleRateHz = 96_000 });
        Assert.Equal(SumCondition.SampleRate, rate.FailedCondition);

        SummabilityResult phase = SummabilityRule.Check(good, good with { IsMinimumPhase = true });
        Assert.Equal(SumCondition.Phase, phase.FailedCondition);

        // The outermost difference is the one named, in the rule's order.
        SummabilityResult first = SummabilityRule.Check(good, new CaptureMeta("r2", "v1", 96_000, false, true));
        Assert.Equal(SumCondition.Round, first.FailedCondition);
    }

    [Fact]
    public void IncompleteProtocolListsTheMissingPoints()
    {
        var car = new CarSetup(ListeningPosition.Driver, SteeringSide.Lhd, Array.AsReadOnly(new[]
        {
            new ChannelSetup("tw-l", "Tweeter L", 1, ChannelRole.Tweeter, ChannelSide.Left, null),
            new ChannelSetup("sub", "Subwoofer", 7, ChannelRole.Subwoofer, ChannelSide.Mono, null)
        }));
        var captures = new List<ProtocolCapture>
        {
            new("tw-l", "p1", CheckStatus.Passed),
            new("tw-l", "p2", CheckStatus.Warning),
            new("tw-l", "p3", CheckStatus.Failed),
            new("sub", "p5", CheckStatus.Passed),
            new("sub", "p1", CheckStatus.Passed)
        };

        ProtocolStatus status = CaptureProtocol.Status(car, captures);

        Assert.False(status.IsComplete);
        // Nine points for the tweeter plus three for the subwoofer (Req. 11.1, 11.2).
        Assert.Equal(12, status.RequiredCount);
        Assert.Equal(4, status.CompletedCount);
        Assert.Contains("tw-l/p4", status.MissingPoints);
        Assert.DoesNotContain("tw-l/p1", status.MissingPoints);
        Assert.Contains("sub/p9", status.MissingPoints);
        Assert.False(status.PassengerPointsOffered);

        // The third accepted subwoofer point completes the subwoofer (Req. 11.2).
        captures.Add(new ProtocolCapture("sub", "p9", CheckStatus.Passed));
        ProtocolStatus updated = CaptureProtocol.Status(car, captures);
        Assert.DoesNotContain("sub/", string.Join(';', updated.MissingPoints));
        Assert.Equal(5, updated.CompletedCount);
    }

    [Fact]
    public void PassengerPointsAreOfferedOnlyWithBothAndNeverRequired()
    {
        var car = new CarSetup(ListeningPosition.Both, SteeringSide.Lhd, Array.AsReadOnly(new[]
        {
            new ChannelSetup("rear-l", "Traseiro L", 9, ChannelRole.Rear, ChannelSide.Left, null)
        }));
        var captures = new List<ProtocolCapture> { new("rear-l", "p5", CheckStatus.Passed) };

        ProtocolStatus status = CaptureProtocol.Status(car, captures);

        Assert.True(status.PassengerPointsOffered);
        Assert.True(status.IsComplete);
        Assert.Equal([ "pa1", "pa2", "pa3" ], CaptureProtocol.OfferedPassengerPoints(ListeningPosition.Both));
        Assert.Empty(CaptureProtocol.OfferedPassengerPoints(ListeningPosition.Driver));
    }

    [Fact]
    public void RearDoorRequiresOnlyTheCentrePoint()
    {
        CarSetup car = new(ListeningPosition.Driver, SteeringSide.Lhd, Array.AsReadOnly(new[]
        {
            new ChannelSetup("rear-r", "Traseiro R", 10, ChannelRole.Rear, ChannelSide.Right, null)
        }));

        Assert.False(CaptureProtocol.Status(car, []).IsComplete);
        Assert.True(CaptureProtocol.Status(car, [new ProtocolCapture("rear-r", "p5", CheckStatus.Passed)]).IsComplete);
    }

    /// <summary>A band-limited impulse arriving at <paramref name="arrivalMs"/>, with a small noise floor.</summary>
    private static double[] BandLimitedImpulse(double arrivalMs, DriverBand band, int sampleRate, double noiseAmplitude = 0.0)
    {
        const int length = 16_384;
        var spectrum = new Complex[length];
        double nyquist = sampleRate / 2.0;
        int half = length / 2;
        for (int bin = 1; bin <= half; bin++)
        {
            double hz = (double)bin * sampleRate / length;
            double weight = hz >= band.LowHz && hz <= band.HighHz ? 1.0 : 0.0;
            Complex value = weight == 0.0
                ? Complex.Zero
                : Complex.FromPolarCoordinates(weight, -2.0 * Math.PI * hz * arrivalMs / 1000.0);
            spectrum[bin] = bin == half ? new Complex(value.Real, 0.0) : value;
            if (bin != half)
            {
                spectrum[length - bin] = Complex.Conjugate(value);
            }
        }

        Fourier.Inverse(spectrum, FourierOptions.Matlab);
        var impulse = new double[length];
        for (int i = 0; i < length; i++)
        {
            impulse[i] = spectrum[i].Real;
        }

        if (noiseAmplitude > 0.0)
        {
            var random = new Random(17);
            for (int i = 0; i < length; i++)
            {
                impulse[i] += (random.NextDouble() * 2.0 - 1.0) * noiseAmplitude;
            }
        }

        return impulse;
    }

    /// <summary>The subwoofer's magnitude with a cabin gain and an optional subsonic high-pass, on a log grid down to
    /// 5 Hz so the 12–20 Hz band is measured.</summary>
    private static IReadOnlyList<CurveValue> SubMagnitude(double cabinGainDb, FilterSetting? subsonic)
    {
        var points = new List<CurveValue>();
        for (int i = 0; i <= 600; i++)
        {
            double hz = 5.0 * Math.Pow(400.0, i / 600.0);
            double liveVariant = cabinGainDb * Math.Log2(hz / 80.0 + 1.0) / Math.Log2(2.0);
            double level = Math.Min(cabinGainDb, Math.Max(-24.0, liveVariant));
            if (subsonic is { } setting)
            {
                var edge = new CrossoverEdge(setting.Family, setting.FrequencyHz, setting.SlopeDbPerOctave);
                level += 20.0 * Math.Log10(Math.Max(
                    CrossoverFilter.Response(new CrossoverSpec(CrossoverKind.HighPass, HighPassEdge: edge), hz, 192_000)
                        .Magnitude, 1e-12));
            }

            points.Add(new CurveValue(hz, level));
        }

        return points;
    }
}
