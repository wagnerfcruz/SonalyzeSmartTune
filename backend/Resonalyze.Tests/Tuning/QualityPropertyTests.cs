using System.Numerics;
using FsCheck.Xunit;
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
/// Properties 16–20 (Req. 3.3, 10.2–10.10, 11.1–11.3, 11.6, 11.7, 11.8): the summability rule, the gate's thresholds, the
/// protocol's completeness, the declared-chain deembedding and the forgotten-subsonic detector.
/// </summary>
public sealed class QualityPropertyTests
{
    private const double RelativeTolerance = 1e-9;

    // Feature: car-audio-alignment-wizard, Property 16: Regra de somabilidade
    // **Validates: Requirements 10.10**
    [Property(MaxTest = 200, Arbitrary = new[] { typeof(QualityGenerators) })]
    public void SummabilityAllowsExactlyWhenAllFourConditionsHold_AndNamesTheFirstThatFails(SummabilityCase sample)
    {
        SummabilityResult result = SummabilityRule.Check(sample.First, sample.Second);

        Assert.Equal(sample.ExpectedCondition is null, result.Allowed);
        Assert.Equal(sample.ExpectedCondition, result.FailedCondition);
        if (result.Allowed)
        {
            Assert.Equal(string.Empty, result.Message);
        }
        else
        {
            Assert.False(string.IsNullOrWhiteSpace(result.Message));
            Assert.Contains(result.FailedCondition switch
            {
                SumCondition.Round => "rodadas diferentes",
                SumCondition.ConfigVersion => "versões de configuração",
                SumCondition.SampleRate => "taxas diferentes",
                _ => "fase"
            }, result.Message);
        }

        // The rule is symmetric: swapping the captures never changes the verdict.
        SummabilityResult swapped = SummabilityRule.Check(sample.Second, sample.First);
        Assert.Equal(result.Allowed, swapped.Allowed);
        Assert.Equal(result.FailedCondition, swapped.FailedCondition);
    }

    // Feature: car-audio-alignment-wizard, Property 17: Limiares dos portões
    // **Validates: Requirements 10.2, 10.3, 10.4, 10.5, 10.6, 10.8, 10.9**
    [Property(MaxTest = 300, Arbitrary = new[] { typeof(QualityGenerators) })]
    public void EachCheckMatchesTheThresholdModel_AndTheOverallIsTheWorstEvaluatedOne(QualityMeasurementCase sample)
    {
        QualityVerdict verdict = QualityGates.Evaluate(sample.ToMeasurements(), DriverBand.Midbass);

        Assert.Equal(ExpectedLoopback(sample), Status(verdict, QualityGates.LoopbackCode));
        Assert.Equal(ExpectedClipping(sample), Status(verdict, QualityGates.ClippingCode));
        Assert.Equal(ExpectedSnr(sample.SnrDb), Status(verdict, QualityGates.SignalToNoiseCode));
        Assert.Equal(ExpectedCoherence(sample.CoherenceMedian), Status(verdict, QualityGates.CoherenceCode));
        Assert.Equal(ExpectedDrift(sample.DriftMs), Status(verdict, QualityGates.DriftCode));
        Assert.Equal(ExpectedFilters(sample.FiltersDeclared), Status(verdict, QualityGates.FiltersDeclaredCode));

        Assert.Equal(ExpectedOverall(verdict.Checks), verdict.Overall);
        // The measurements alone answer the six threshold checks; the capture-based overload adds the absolute polarity
        // as information (Req. 10.12) without changing the verdict (Req. 10.14).
        Assert.Equal(QualityGates.Codes, verdict.Checks.Select(check => check.Code).ToArray());
        Assert.All(verdict.Checks, check => Assert.False(string.IsNullOrWhiteSpace(check.Message)));
    }

    // Feature: car-audio-alignment-wizard, Property 18: Completude do protocolo
    // **Validates: Requirements 3.3, 11.1, 11.2, 11.3, 11.8**
    [Property(MaxTest = 150, Arbitrary = new[] { typeof(QualityGenerators) })]
    public void MissingPointsAreExactlyTheRequiredOnesWithoutAnAcceptedCapture(ProtocolCase sample)
    {
        CarSetup car = sample.Car;
        IReadOnlyList<ProtocolCapture> captures = sample.ToCaptures();
        ProtocolStatus status = CaptureProtocol.Status(car, captures);

        Assert.Equal(car.Channels.Count, status.Channels.Count);
        Assert.Equal(car.ListeningPosition == ListeningPosition.Both, status.PassengerPointsOffered);

        foreach (ChannelProtocolStatus channel in status.Channels)
        {
            IReadOnlyList<string> required = CaptureProtocol.RequiredPoints(channel.Role);
            Assert.Equal(required, channel.RequiredPoints);

            // Every missing point is required, and every completed point is not missing.
            foreach (string point in channel.MissingPoints)
            {
                Assert.Contains(point, required);
                Assert.DoesNotContain(captures, capture => IsDone(capture, channel.ChannelId, point));
            }

            int done = required.Count(point =>
                captures.Any(capture => IsDone(capture, channel.ChannelId, point)));
            if (channel.Role == ChannelRole.Subwoofer)
            {
                // The subwoofer needs at least three of its nine points (Req. 11.2).
                int expectedMissing = Math.Max(0, CaptureProtocol.SubwooferMinimumPoints - done);
                Assert.Equal(expectedMissing, channel.MissingPoints.Count);
                Assert.Equal(Math.Min(done, CaptureProtocol.SubwooferMinimumPoints), channel.CompletedCount);
            }
            else
            {
                Assert.Equal(required.Count - done, channel.MissingPoints.Count);
                Assert.Equal(done, channel.CompletedCount);
            }
        }

        // The solution step is blocked exactly when some channel is missing a point (Req. 11.8).
        Assert.Equal(status.Channels.Any(channel => !channel.IsComplete), !status.IsComplete);
        Assert.Equal(status.RequiredCount - status.CompletedCount, status.MissingPoints.Count);

        // The passenger's points are never required (Req. 3.3).
        foreach (ChannelProtocolStatus channel in status.Channels)
        {
            Assert.DoesNotContain(channel.RequiredPoints, CaptureProtocol.PassengerPoints.Contains);
        }
    }

    // Feature: car-audio-alignment-wizard, Property 19: Desconto dos filtros declarados
    // **Validates: Requirements 11.6**
    [Property(MaxTest = 150, Arbitrary = new[] { typeof(QualityGenerators) })]
    public void DeembeddingDividesTheChainOut_AndNullsTheBinsWhereItCarriesNothing(DeembedCase sample)
    {
        Complex[] chain = ChainDeembedder.ChainResponse(sample.Frequencies, sample.Chain, sample.ProcessorSampleRateHz);

        var capture = new Complex[sample.Frequencies.Count];
        for (int i = 0; i < capture.Length; i++)
        {
            capture[i] = sample.Plant[i] * chain[i];
        }

        DeembedResult result = ChainDeembedder.Deembed(
            capture, sample.Frequencies, sample.Chain, sample.ProcessorSampleRateHz);

        Assert.Equal(sample.Frequencies.Count, result.Plant.Count);

        // The floor is decided on the magnitude before the unit-modulus factors (delay, rotation, all-pass): their product
        // can round an exactly −40 dB gain to 0.009999999999999998 and drop a bin the contract keeps.
        double[] floorDecisions = ChainDeembedder.ChainMagnitude(
            sample.Frequencies, sample.Chain, sample.ProcessorSampleRateHz);
        double floorAmplitude = Math.Pow(10.0, ChainDeembedder.FloorDb / 20.0);
        for (int i = 0; i < capture.Length; i++)
        {
            double divisorMagnitude = floorDecisions[i];
            if (divisorMagnitude >= floorAmplitude)
            {
                Complex? recovered = result.Plant[i];
                Assert.NotNull(recovered);
                double relative = (recovered!.Value - sample.Plant[i]).Magnitude /
                                  Math.Max(sample.Plant[i].Magnitude, 1e-12);
                Assert.True(
                    relative <= RelativeTolerance,
                    $"bin {i} at {sample.Frequencies[i]:0.##} Hz drifted by {relative:0.###}");
            }
            else
            {
                Assert.Null(result.Plant[i]);
            }
        }
    }

    // Feature: car-audio-alignment-wizard, Property 20: Detector de subsônico não declarado
    // **Validates: Requirements 11.7**
    [Property(MaxTest = 200, Arbitrary = new[] { typeof(QualityGenerators) })]
    public void SubsonicWarningFiresExactlyAbove18DbPerOctaveWithNoHighPassDeclared(SubResponseCase sample)
    {
        IReadOnlyList<CurveValue> magnitude = SubMagnitude(sample);
        DeclaredChain declared = sample.Declared && sample.HasSubsonic
            ? new DeclaredChain(HighPass: new FilterSetting(
                sample.HighPassFamily, sample.HighPassSlope, sample.HighPassHz))
            : DeclaredChain.Transparent;

        QualityCheck check = ForgottenSubsonicDetector.Check(magnitude, declared, sample.LowestMeasuredHz);

        if (sample.LowestMeasuredHz > ForgottenSubsonicDetector.LowHz)
        {
            // The measured band starts above 12 Hz: the slope would be an extrapolation (Req. 11.7).
            Assert.Equal(CheckStatus.NotEvaluated, check.Status);
            return;
        }

        Assert.NotEqual(CheckStatus.NotEvaluated, check.Status);
        double slope = MagnitudeSlope.DbPerOctave(magnitude, ForgottenSubsonicDetector.LowHz,
            ForgottenSubsonicDetector.HighHz)!.Value;
        bool undeclaredHighPass = !declared.HasHighPass;
        bool warns = slope > ForgottenSubsonicDetector.WarningSlopeDbPerOctave && undeclaredHighPass;

        Assert.Equal(warns ? CheckStatus.Warning : CheckStatus.Passed, check.Status);
        Assert.Equal(slope, check.Value!.Value, precision: 6);
        if (warns)
        {
            Assert.StartsWith(ForgottenSubsonicDetector.Message, check.Message);
        }
    }

    private static bool IsDone(ProtocolCapture capture, string channelId, string point) =>
        capture.Kind == CaptureKind.Acoustic &&
        string.Equals(capture.ChannelId, channelId, StringComparison.Ordinal) &&
        string.Equals(capture.PointId, point, StringComparison.Ordinal) &&
        capture.Verdict is CheckStatus.Passed or CheckStatus.Warning;

    private static CheckStatus Status(QualityVerdict verdict, string code) =>
        verdict.Checks.Single(check => check.Code == code).Status;

    private static CheckStatus ExpectedLoopback(QualityMeasurementCase sample) =>
        !sample.HasLoopback ? CheckStatus.Failed
        : sample.LoopbackPeakDbfs is { } peak
            ? peak < QualityGates.LoopbackMinimumDbfs ? CheckStatus.Failed : CheckStatus.Passed
            : CheckStatus.NotEvaluated;

    private static CheckStatus ExpectedClipping(QualityMeasurementCase sample)
    {
        if (sample.Clipping == true)
        {
            return CheckStatus.Failed;
        }

        return sample.ClippingPeak is { } peak
            ? peak >= QualityGates.ClippingCeilingDbfs ? CheckStatus.Failed : CheckStatus.Passed
            : CheckStatus.NotEvaluated;
    }

    private static CheckStatus ExpectedSnr(double? snr) => snr is not { } value
        ? CheckStatus.NotEvaluated
        : value < QualityGates.SignalToNoiseMinimumDb ? CheckStatus.Failed
        : value < QualityGates.SignalToNoiseWarningDb ? CheckStatus.Warning
        : CheckStatus.Passed;

    private static CheckStatus ExpectedCoherence(double? median) => median is not { } value
        ? CheckStatus.NotEvaluated
        : value < QualityGates.CoherenceMinimum ? CheckStatus.Failed : CheckStatus.Passed;

    private static CheckStatus ExpectedDrift(double? drift)
    {
        if (drift is not { } value)
        {
            return CheckStatus.NotEvaluated;
        }

        double magnitude = Math.Abs(value);
        return magnitude > QualityGates.DriftMaximumMs ? CheckStatus.Failed
            : magnitude >= QualityGates.DriftWarningMs ? CheckStatus.Warning
            : CheckStatus.Passed;
    }

    private static CheckStatus ExpectedFilters(bool? declared) => declared switch
    {
        null => CheckStatus.NotEvaluated,
        true => CheckStatus.Passed,
        _ => CheckStatus.Failed
    };

    private static CheckStatus ExpectedOverall(IReadOnlyList<QualityCheck> checks)
    {
        CheckStatus worst = CheckStatus.NotEvaluated;
        bool any = false;
        foreach (QualityCheck check in checks)
        {
            if (check.Status == CheckStatus.NotEvaluated)
            {
                continue;
            }

            if (!any || check.Status > worst)
            {
                worst = check.Status;
            }

            any = true;
        }

        return any ? worst : CheckStatus.NotEvaluated;
    }

    /// <summary>
    /// The subwoofer's magnitude between 5 Hz and 2 kHz: a cabin gain that rises towards the low end, plus the subsonic
    /// high-pass when the sample has one.
    /// </summary>
    private static IReadOnlyList<CurveValue> SubMagnitude(SubResponseCase sample)
    {
        const int points = 800;
        var curve = new CurveValue[points];
        FilterSetting? subsonic = sample.HasSubsonic
            ? new FilterSetting(sample.HighPassFamily, sample.HighPassSlope, sample.HighPassHz)
            : null;
        CrossoverEdge? edge = subsonic is { } setting
            ? new CrossoverEdge(setting.Family, setting.FrequencyHz, setting.SlopeDbPerOctave)
            : null;

        for (int i = 0; i < points; i++)
        {
            double hz = 5.0 * Math.Pow(400.0, (double)i / (points - 1));

            // Cabin gain: a shelf that adds the sample's gain below 80 Hz and nothing above, so the base slope between
            // 12 and 20 Hz stays small unless a subsonic filter is there.
            double cabin = sample.CabinGainDb / (1.0 + Math.Pow(hz / 80.0, 2.0));
            double level = cabin;
            if (edge is { } highPass)
            {
                Complex response = CrossoverFilter.Response(
                    new CrossoverSpec(CrossoverKind.HighPass, HighPassEdge: highPass), hz, 192_000);
                level += 20.0 * Math.Log10(Math.Max(response.Magnitude, 1e-15));
            }

            curve[i] = new CurveValue(hz, level);
        }

        return Array.AsReadOnly(curve);
    }
}
