using Resonalyze.Dsp;
using Resonalyze.Tuning.Quality;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The MMM observation contract (T21.2): the calibration is applied exactly once and cannot be applied again; a base SPL
/// change between rounds is identifiable; the observation always declares itself a statistical magnitude, so no consumer
/// can read it as a complex response.
/// </summary>
public sealed class MmmObservationTests
{
    private static readonly MmmStreamingOptions Options = new(48_000, 4096, 0.5);

    private static readonly double[] Frequencies = [100.0, 1_000.0, 10_000.0];

    private static readonly MmmCalibrationPoint[] Calibration =
    [
        new(100.0, 0.0),
        new(1_000.0, 2.0),
        new(10_000.0, 4.0)
    ];

    private static MmmObservation Build(
        IReadOnlyList<IReadOnlyList<double?>> subAverages,
        double? baseSplDb = null,
        MmmBaseOrigin origin = MmmBaseOrigin.Unknown,
        IReadOnlyList<MmmCalibrationPoint>? calibration = null,
        string id = "mmm-1",
        string roundId = "r1") =>
        MmmRoundBuilder.Build(
            id,
            roundId,
            "sub",
            "banco dianteiro",
            Options,
            acceptedFrames: 12,
            excludedFrames: 1,
            dropouts: [new MmmDropout(1000, 200, MmmStreamingAccumulator.DropoutReasons.Silence)],
            frequenciesHz: Frequencies,
            subAveragesDb: subAverages,
            baseSplDb: baseSplDb,
            baseOrigin: origin,
            unit: MmmRoundBuilder.SplUnit,
            calibrationPoints: calibration,
            controlsBefore: "gain 12h",
            controlsAfter: "gain 12h",
            acquisitionCondition: "tripé, janelas fechadas",
            createdUtc: DateTimeOffset.UtcNow);

    [Fact]
    public void CalibrationIsAppliedExactlyOnce()
    {
        // Two sub-averages at 0 dB and 0 dB: with the calibration the mean is the correction, not twice it.
        IReadOnlyList<IReadOnlyList<double?>> subAverages =
        [
            new double?[] { 0.0, 0.0, 0.0 },
            new double?[] { 0.0, 0.0, 0.0 }
        ];

        MmmObservation observation = Build(subAverages, calibration: Calibration);

        Assert.Equal(MmmCalibrationState.Applied, observation.CalibrationState);
        Assert.True(observation.HasCalibration);
        Assert.Equal(0.0, observation.MeanDb[0]!.Value, 12);
        Assert.Equal(2.0, observation.MeanDb[1]!.Value, 12);
        Assert.Equal(4.0, observation.MeanDb[2]!.Value, 12);
    }

    [Fact]
    public void RecalibratingAnObservationIsRefused()
    {
        MmmObservation observation = Build(
            [new double?[] { 0.0, 0.0, 0.0 }],
            calibration: Calibration);

        Assert.Throws<InvalidOperationException>(() => observation.Recalibrate(Calibration));
    }

    [Fact]
    public void WithoutCalibration_TheLevelsAreRaw()
    {
        MmmObservation observation = Build([new double?[] { 1.0, 2.0, 3.0 }]);

        Assert.Equal(MmmCalibrationState.None, observation.CalibrationState);
        Assert.False(observation.HasCalibration);
        Assert.Equal(1.0, observation.MeanDb[0]!.Value, 12);
        Assert.Equal(2.0, observation.MeanDb[1]!.Value, 12);
        Assert.Equal(3.0, observation.MeanDb[2]!.Value, 12);
    }

    [Fact]
    public void BaseChangeBetweenRounds_IsIdentifiable()
    {
        MmmObservation earlier = Build([new double?[] { 0.0, 0.0, 0.0 }], baseSplDb: 85.0, origin: MmmBaseOrigin.Measured, roundId: "r1");
        MmmObservation later = Build([new double?[] { 0.0, 0.0, 0.0 }], baseSplDb: 91.0, origin: MmmBaseOrigin.Measured, roundId: "r2");

        MmmBaseChange? change = MmmRoundBuilder.BaseChange(earlier, later);

        Assert.NotNull(change);
        Assert.Equal(85.0, change.FromDb);
        Assert.Equal(91.0, change.ToDb);
        Assert.Equal(6.0, change.DeltaDb, 12);
        Assert.True(change.ExceedsTolerance);
        Assert.Contains("mudou", change.Message);
    }

    [Fact]
    public void BaseChangeWithinTolerance_IsNotFlagged()
    {
        MmmObservation earlier = Build([new double?[] { 0.0, 0.0, 0.0 }], baseSplDb: 85.0, origin: MmmBaseOrigin.Measured, roundId: "r1");
        MmmObservation later = Build([new double?[] { 0.0, 0.0, 0.0 }], baseSplDb: 85.5, origin: MmmBaseOrigin.Measured, roundId: "r2");

        MmmBaseChange? change = MmmRoundBuilder.BaseChange(earlier, later);

        Assert.NotNull(change);
        Assert.False(change.ExceedsTolerance);
    }

    [Fact]
    public void UnknownBase_NeverComparesAsAChange()
    {
        MmmObservation earlier = Build([new double?[] { 0.0, 0.0, 0.0 }], baseSplDb: null, origin: MmmBaseOrigin.Unknown, roundId: "r1");
        MmmObservation later = Build([new double?[] { 0.0, 0.0, 0.0 }], baseSplDb: 90.0, origin: MmmBaseOrigin.Measured, roundId: "r2");

        Assert.Null(MmmRoundBuilder.BaseChange(earlier, later));
        Assert.Null(earlier.BaseSplDb);
    }

    [Fact]
    public void ObservationIsAlwaysAStatisticalMagnitude()
    {
        MmmObservation observation = Build([new double?[] { 0.0, 0.0, 0.0 }]);

        Assert.True(observation.IsStatisticalMagnitudeOnly);
        Assert.Equal("MMM", MmmObservation.Quantity);
    }

    [Fact]
    public void SpreadAndUncertainty_NeedTwoSubAverages()
    {
        IReadOnlyList<IReadOnlyList<double?>> one = [new double?[] { 0.0, 0.0, 0.0 }];
        MmmObservation single = Build(one);
        Assert.Null(single.SpreadDb[0]);
        Assert.Null(single.UncertaintyDb[0]);

        IReadOnlyList<IReadOnlyList<double?>> two =
        [
            new double?[] { 0.0, 0.0, 0.0 },
            new double?[] { 6.0, 6.0, 6.0 }
        ];
        MmmObservation pair = Build(two);
        Assert.Equal(6.0, pair.SpreadDb[0]!.Value, 12);
        // Standard error of {0, 6}: sd = 4.2426, se = 3.0.
        Assert.Equal(3.0, pair.UncertaintyDb[0]!.Value, 12);
    }

    [Fact]
    public void NullBands_StayNull()
    {
        MmmObservation observation = Build([new double?[] { 0.0, null, 0.0 }]);

        Assert.Equal(0.0, observation.MeanDb[0]!.Value, 12);
        Assert.Null(observation.MeanDb[1]);
        Assert.Equal(0.0, observation.MeanDb[2]!.Value, 12);
    }

    [Fact]
    public void SubAveragesOnDifferentGrids_AreRefused()
    {
        Assert.Throws<ArgumentException>(() => Build(
        [
            new double?[] { 0.0, 0.0, 0.0 },
            new double?[] { 0.0, 0.0 }
        ]));
    }

    [Fact]
    public void CorrectionDb_InterpolatesAndHoldsTheEdges()
    {
        Assert.Equal(0.0, MmmRoundBuilder.CorrectionDb(Calibration, 50.0), 12);
        Assert.Equal(1.0, MmmRoundBuilder.CorrectionDb(Calibration, 550.0), 12);
        Assert.Equal(4.0, MmmRoundBuilder.CorrectionDb(Calibration, 20_000.0), 12);
        Assert.Equal(0.0, MmmRoundBuilder.CorrectionDb([], 1_000.0), 12);
    }

    [Fact]
    public void DropoutsAreStoredWithTheirReason()
    {
        MmmObservation observation = Build([new double?[] { 0.0, 0.0, 0.0 }]);

        MmmDropoutDto dropout = Assert.Single(observation.Dropouts);
        Assert.Equal(1000, dropout.StartSample);
        Assert.Equal(200, dropout.LengthSamples);
        Assert.Equal(MmmStreamingAccumulator.DropoutReasons.Silence, dropout.Reason);
        Assert.Equal(1, observation.ExcludedFrames);
        Assert.Equal(12, observation.AcceptedFrames);
    }

    // AUDITORIA T21 — bloqueante 3: a known base anchors the tonal mean by the same convention as the level series
    // (dBFS + base), so the mean and the series agree and changing the base shifts both by the same amount.
    [Fact]
    public void KnownBase_AnchorsTheTonalMean()
    {
        MmmObservation unanchored = Build([new double?[] { -30.0, -30.0, -30.0 }]);
        MmmObservation anchored = Build([new double?[] { -30.0, -30.0, -30.0 }], baseSplDb: 85.0, origin: MmmBaseOrigin.Measured);

        Assert.Equal(-30.0, unanchored.MeanDb[0]!.Value, 12);
        Assert.Equal(55.0, anchored.MeanDb[0]!.Value, 12);
        Assert.Equal(85.0, anchored.BaseSplDb);
        Assert.Equal(MmmBaseOrigin.Measured, anchored.BaseOrigin);

        // The spread is a difference of levels: the base cancels and must not change it.
        Assert.Null(anchored.SpreadDb[0]);
    }

    // AUDITORIA T21 — atenção 4: the sentence uses Brazilian Portuguese numbers (decimal comma).
    [Fact]
    public void BaseChangeMessage_UsesBrazilianDecimalComma()
    {
        MmmObservation earlier = Build([new double?[] { 0.0, 0.0, 0.0 }], baseSplDb: 85.0, origin: MmmBaseOrigin.Measured, roundId: "r1");
        MmmObservation later = Build([new double?[] { 0.0, 0.0, 0.0 }], baseSplDb: 91.25, origin: MmmBaseOrigin.Measured, roundId: "r2");

        MmmBaseChange change = MmmRoundBuilder.BaseChange(earlier, later)!;

        Assert.Contains("85,00", change.Message);
        Assert.Contains("91,25", change.Message);
        Assert.DoesNotContain("85.00", change.Message);
    }

    // AUDITORIA T21 — atenção 5: the unit, the base and the calibration are validated.
    [Fact]
    public void InvalidUnitIsRefused()
    {
        Assert.Throws<ArgumentException>(() => MmmRoundBuilder.Build(
            "mmm-1", "r1", "sub", "banco", Options, 12, 1, Array.Empty<MmmDropout>(),
            Frequencies, [new double?[] { 0.0, 0.0, 0.0 }], null, MmmBaseOrigin.Unknown,
            "dB PA", null, null, null, null, DateTimeOffset.UtcNow));
    }

    [Fact]
    public void KnownBaseWithoutAValueIsRefused()
    {
        Assert.Throws<ArgumentException>(() => MmmRoundBuilder.Build(
            "mmm-1", "r1", "sub", "banco", Options, 12, 1, Array.Empty<MmmDropout>(),
            Frequencies, [new double?[] { 0.0, 0.0, 0.0 }], null, MmmBaseOrigin.Measured,
            MmmRoundBuilder.SplUnit, null, null, null, null, DateTimeOffset.UtcNow));

        Assert.Throws<ArgumentException>(() => MmmRoundBuilder.Build(
            "mmm-1", "r1", "sub", "banco", Options, 12, 1, Array.Empty<MmmDropout>(),
            Frequencies, [new double?[] { 0.0, 0.0, 0.0 }], double.NaN, MmmBaseOrigin.Nominal,
            MmmRoundBuilder.SplUnit, null, null, null, null, DateTimeOffset.UtcNow));
    }

    [Fact]
    public void CalibrationNeedsTwoAscendingFinitePoints()
    {
        Assert.Throws<ArgumentException>(() => MmmRoundBuilder.ValidateCalibration([new(1_000.0, 0.0)]));
        Assert.Throws<ArgumentException>(() => MmmRoundBuilder.ValidateCalibration([new(1_000.0, 0.0), new(1_000.0, 1.0)]));
        Assert.Throws<ArgumentException>(() => MmmRoundBuilder.ValidateCalibration([new(2_000.0, 0.0), new(1_000.0, 1.0)]));
        Assert.Throws<ArgumentException>(() => MmmRoundBuilder.ValidateCalibration([new(0.0, 0.0), new(1_000.0, 1.0)]));
        Assert.Throws<ArgumentException>(() => MmmRoundBuilder.ValidateCalibration([new(100.0, double.NaN), new(1_000.0, 1.0)]));

        MmmRoundBuilder.ValidateCalibration([new(100.0, 0.0), new(1_000.0, 1.0)]);
    }

    // AUDITORIA T21 — atenção 6: two rounds of different channels are not a base change of one channel.
    [Fact]
    public void BaseChangeBetweenDifferentChannels_IsRefused()
    {
        MmmObservation sub = Build([new double?[] { 0.0, 0.0, 0.0 }], baseSplDb: 85.0, origin: MmmBaseOrigin.Measured, roundId: "r1");
        MmmObservation midbass = MmmRoundBuilder.Build(
            "mmm-2", "r2", "mb-l", "banco", Options, 12, 1, Array.Empty<MmmDropout>(),
            Frequencies, [new double?[] { 0.0, 0.0, 0.0 }], 85.0, MmmBaseOrigin.Measured,
            MmmRoundBuilder.SplUnit, null, null, null, null, DateTimeOffset.UtcNow);

        Assert.Throws<ArgumentException>(() => MmmRoundBuilder.BaseChange(sub, midbass));
    }
}
