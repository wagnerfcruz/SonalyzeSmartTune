using System.Text.Json.Serialization;
using Resonalyze.Dsp;

namespace Resonalyze.Tuning.Quality;

/// <summary>How the SPL base of an MMM round was established. Stored and exchanged as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<MmmBaseOrigin>))]
public enum MmmBaseOrigin
{
    /// <summary>A calibrated SPL meter read the level at the reference position before the round.</summary>
    Measured = 0,

    /// <summary>The DSP's or the amplifier's specification, not a measurement.</summary>
    Nominal = 1,

    /// <summary>Nobody established the base; the levels carry no absolute meaning.</summary>
    Unknown = 2
}

/// <summary>How the microphone calibration of an MMM round is carried. Stored and exchanged as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<MmmCalibrationState>))]
public enum MmmCalibrationState
{
    /// <summary>No calibration was loaded: the levels are raw.</summary>
    None = 0,

    /// <summary>A calibration was loaded and applied to the observation's levels, exactly once.</summary>
    Applied = 1
}

/// <summary>
/// One MMM observation (T21.2): the tonal mean of a moving-microphone round, with everything a later consumer needs to
/// know what the numbers are and are not. The levels are a statistical magnitude — the power average of many windows
/// over many microphone positions — so the observation carries no impulse response, no phase and no arrival time, and
/// every consumer that needs a complex response must refuse it (<c>isStatisticalMagnitudeOnly</c>).
/// </summary>
/// <param name="Id">Unique within the project.</param>
/// <param name="RoundId">The round the observation belongs to.</param>
/// <param name="ChannelId">The channel or group that played, e.g. "sub" or "all".</param>
/// <param name="Region">Where the microphone moved: the region the levels describe.</param>
/// <param name="SampleRateHz">The rate the stream was captured at, in Hz.</param>
/// <param name="WindowLengthSamples">The analysis window length, in samples.</param>
/// <param name="OverlapFraction">How much of each window the next one repeats.</param>
/// <param name="AcceptedFrames">Windows whose power entered the accumulation.</param>
/// <param name="ExcludedFrames">Windows excluded whole because they touched a dropout.</param>
/// <param name="Dropouts">The continuity failures found, in stream order.</param>
/// <param name="FrequenciesHz">The band grid the levels are on, ascending.</param>
/// <param name="MeanDb">The tonal mean per band, in dB; null where no accepted window measured the band.</param>
/// <param name="SpreadDb">The spatial dispersion per band, in dB: the range between the loudest and the quietest
/// sub-average; null where fewer than two sub-averages measured the band.</param>
/// <param name="UncertaintyDb">The statistical uncertainty per band, in dB: the standard error of the mean of the
/// sub-averages; null where fewer than two sub-averages measured the band.</param>
/// <param name="Unit">What the levels are in: "dB SPL" or "LUFS".</param>
/// <param name="BaseSplDb">The SPL base the levels are anchored to, in dB SPL; null when the origin is Unknown.</param>
/// <param name="BaseOrigin">How the base was established.</param>
/// <param name="CalibrationState">Whether a microphone calibration was applied to the levels.</param>
/// <param name="CalibrationPoints">The calibration curve applied, as (Hz, dB) pairs; null when none was.</param>
/// <param name="ControlsBefore">The shared physical controls before the round, as the user read them; null when not
/// recorded.</param>
/// <param name="ControlsAfter">The shared physical controls after the round; null when not recorded.</param>
/// <param name="AcquisitionCondition">How the acquisition went, as the user described it; null when not recorded.</param>
/// <param name="CreatedUtc">When the observation was taken, in UTC.</param>
/// <param name="LevelSeries">The level/continuity series of the round, one sample per decided window; null in an
/// observation stored before the series was kept.</param>
/// <param name="ValidFrameCountsByBand">How many valid windows each frequency had. A mean of exact silence has no level in
/// dB and is null like a band nobody measured; this is what tells them apart: above zero, heard as silence; zero, never
/// measured. Null when unknown, as in an observation stored before it was recorded.</param>
public sealed record MmmObservation(
    string Id,
    string RoundId,
    string ChannelId,
    string Region,
    int SampleRateHz,
    int WindowLengthSamples,
    double OverlapFraction,
    int AcceptedFrames,
    int ExcludedFrames,
    IReadOnlyList<MmmDropoutDto> Dropouts,
    IReadOnlyList<double> FrequenciesHz,
    IReadOnlyList<double?> MeanDb,
    IReadOnlyList<double?> SpreadDb,
    IReadOnlyList<double?> UncertaintyDb,
    string Unit,
    double? BaseSplDb,
    MmmBaseOrigin BaseOrigin,
    MmmCalibrationState CalibrationState,
    IReadOnlyList<MmmCalibrationPoint>? CalibrationPoints,
    string? ControlsBefore,
    string? ControlsAfter,
    string? AcquisitionCondition,
    DateTimeOffset CreatedUtc,
    IReadOnlyList<MmmLevelSample>? LevelSeries = null,
    IReadOnlyList<int>? ValidFrameCountsByBand = null)
{
    /// <summary>The quantity name that marks a statistical MMM magnitude wherever a capture carries one.</summary>
    public const string Quantity = "MMM";

    /// <summary>Always true: an MMM observation is a statistical magnitude, never a complex response.</summary>
    public bool IsStatisticalMagnitudeOnly => true;

    /// <summary>True when the observation carries a usable calibration curve.</summary>
    public bool HasCalibration => CalibrationState == MmmCalibrationState.Applied && CalibrationPoints is { Count: >= 2 };

    /// <summary>
    /// Refused: the calibration is already in the levels. A caller that wants another calibration must rebuild the
    /// observation from the round's raw sub-averages, so the correction is never applied twice.
    /// </summary>
    /// <exception cref="InvalidOperationException">Always.</exception>
    public MmmObservation Recalibrate(IReadOnlyList<MmmCalibrationPoint> calibrationPoints) =>
        throw new InvalidOperationException(
            "A calibração já foi aplicada a esta observação: reprocesse a rodada a partir das sub-médias para trocá-la.");

    /// <summary>The calibration correction at <paramref name="frequencyHz"/>, in dB; 0 when none was applied.</summary>
    public double CalibrationDb(double frequencyHz)
    {
        if (!HasCalibration || !double.IsFinite(frequencyHz) || frequencyHz <= 0.0)
        {
            return 0.0;
        }

        IReadOnlyList<MmmCalibrationPoint> points = CalibrationPoints!;
        if (frequencyHz <= points[0].FrequencyHz)
        {
            return points[0].Decibels;
        }

        for (int i = 1; i < points.Count; i++)
        {
            if (frequencyHz <= points[i].FrequencyHz)
            {
                MmmCalibrationPoint low = points[i - 1];
                MmmCalibrationPoint high = points[i];
                double span = high.FrequencyHz - low.FrequencyHz;
                if (span <= 0.0)
                {
                    return low.Decibels;
                }

                double fraction = (frequencyHz - low.FrequencyHz) / span;
                return low.Decibels + fraction * (high.Decibels - low.Decibels);
            }
        }

        return points[^1].Decibels;
    }
}

/// <summary>One point of an MMM round's microphone calibration.</summary>
/// <param name="FrequencyHz">The frequency, in Hz.</param>
/// <param name="Decibels">The correction at the frequency, in dB.</param>
public sealed record MmmCalibrationPoint(double FrequencyHz, double Decibels);

/// <summary>One continuity failure of an MMM round, as the observation stores it.</summary>
/// <param name="StartSample">The index of the first sample of the failed stretch.</param>
/// <param name="LengthSamples">How many samples the failed stretch runs for.</param>
/// <param name="Reason">Why the stretch was excluded: "silence" or "nonFinite".</param>
public sealed record MmmDropoutDto(long StartSample, int LengthSamples, string Reason);

/// <summary>One sample of an MMM round's level/continuity series, as the observation stores it.</summary>
/// <param name="TimeSeconds">When the window starts, in seconds from the start of the stream.</param>
/// <param name="LevelDbfs">The window's RMS level, in dBFS; null for digital silence, which has no finite level.</param>
/// <param name="Continuous">True when the window was accumulated; false when a dropout excluded it whole.</param>
public sealed record MmmLevelSample(double TimeSeconds, double? LevelDbfs, bool Continuous);

/// <summary>
/// The MMM round builder (T21.2): turns the raw accumulation of a moving-microphone round into an
/// <see cref="MmmObservation"/>, applying the SPL base and the microphone calibration exactly once and computing the
/// spatial dispersion and the statistical uncertainty from the round's sub-averages.
/// </summary>
public static class MmmRoundBuilder
{
    /// <summary>The unit of the levels when the base is SPL.</summary>
    public const string SplUnit = "dB SPL";

    /// <summary>The unit of the levels when the round was integrated as loudness.</summary>
    public const string LufsUnit = "LUFS";

    /// <summary>
    /// Builds the observation of one round. The calibration is applied to the sub-averages here, once, and the state is
    /// recorded on the observation, so a later reprocessing of the same round refuses to apply it again.
    /// </summary>
    /// <param name="id">The observation's id, unique within the project.</param>
    /// <param name="roundId">The round the observation belongs to.</param>
    /// <param name="channelId">The channel or group that played.</param>
    /// <param name="region">Where the microphone moved.</param>
    /// <param name="options">What the stream was accumulated with.</param>
    /// <param name="acceptedFrames">Windows whose power entered the accumulation.</param>
    /// <param name="excludedFrames">Windows excluded whole because they touched a dropout.</param>
    /// <param name="dropouts">The continuity failures found, in stream order.</param>
    /// <param name="frequenciesHz">The band grid the sub-averages are on, ascending.</param>
    /// <param name="subAveragesDb">The per-band level of each sub-average (each window group), in dB; null where the
    /// sub-average did not measure the band.</param>
    /// <param name="baseSplDb">The SPL base the levels are anchored to; null when unknown.</param>
    /// <param name="baseOrigin">How the base was established.</param>
    /// <param name="unit">What the levels are in: <see cref="SplUnit"/> or <see cref="LufsUnit"/>.</param>
    /// <param name="calibrationPoints">The microphone calibration to apply, as (Hz, dB) pairs; null when none.</param>
    /// <param name="controlsBefore">The shared physical controls before the round; null when not recorded.</param>
    /// <param name="controlsAfter">The shared physical controls after the round; null when not recorded.</param>
    /// <param name="acquisitionCondition">How the acquisition went; null when not recorded.</param>
    /// <param name="createdUtc">When the observation was taken.</param>
    /// <param name="levelSeries">The level/continuity series of the round; null when not kept.</param>
    /// <param name="subAverageBandCounts">How many accepted windows contributed to each band of each sub-average; when
    /// provided, <see cref="MmmObservation.MeanDb"/> is the window-weighted power mean so it does not depend on
    /// <c>FramesPerSubAverage</c>. Null keeps equal weights for legacy callers.</param>
    /// <exception cref="ArgumentException">The sub-averages are not all on the same grid, or the grid is empty.</exception>
    public static MmmObservation Build(
        string id,
        string roundId,
        string channelId,
        string region,
        MmmStreamingOptions options,
        int acceptedFrames,
        int excludedFrames,
        IReadOnlyList<MmmDropout> dropouts,
        IReadOnlyList<double> frequenciesHz,
        IReadOnlyList<IReadOnlyList<double?>> subAveragesDb,
        double? baseSplDb,
        MmmBaseOrigin baseOrigin,
        string unit,
        IReadOnlyList<MmmCalibrationPoint>? calibrationPoints,
        string? controlsBefore,
        string? controlsAfter,
        string? acquisitionCondition,
        DateTimeOffset createdUtc,
        IReadOnlyList<MmmLevelSample>? levelSeries = null,
        IReadOnlyList<IReadOnlyList<int>>? subAverageBandCounts = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(frequenciesHz);
        ArgumentNullException.ThrowIfNull(subAveragesDb);
        if (frequenciesHz.Count == 0)
        {
            throw new ArgumentException("A grade de frequências não pode estar vazia.", nameof(frequenciesHz));
        }

        if (string.IsNullOrWhiteSpace(unit))
        {
            throw new ArgumentException("A unidade dos níveis precisa ser informada.", nameof(unit));
        }

        if (!string.Equals(unit, SplUnit, StringComparison.Ordinal) &&
            !string.Equals(unit, LufsUnit, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                $"A unidade dos níveis precisa ser \"{SplUnit}\" ou \"{LufsUnit}\".", nameof(unit));
        }

        if (!Enum.IsDefined(baseOrigin))
        {
            throw new ArgumentException("A origem da base SPL informada não é válida.", nameof(baseOrigin));
        }

        if (baseOrigin != MmmBaseOrigin.Unknown && (baseSplDb is not { } baseValue || !double.IsFinite(baseValue)))
        {
            throw new ArgumentException(
                "Uma base SPL com origem conhecida precisa de um valor finito em dB SPL.", nameof(baseSplDb));
        }

        if (calibrationPoints is not null)
        {
            ValidateCalibration(calibrationPoints);
        }

        foreach (IReadOnlyList<double?> subAverage in subAveragesDb)
        {
            if (subAverage.Count != frequenciesHz.Count)
            {
                throw new ArgumentException(
                    "Cada sub-média precisa estar na mesma grade de frequências.", nameof(subAveragesDb));
            }
        }

        if (subAverageBandCounts is not null)
        {
            if (subAverageBandCounts.Count != subAveragesDb.Count)
            {
                throw new ArgumentException(
                    "As contagens de janelas por sub-média precisam corresponder às sub-médias informadas.",
                    nameof(subAverageBandCounts));
            }

            foreach (IReadOnlyList<int> counts in subAverageBandCounts)
            {
                if (counts is null || counts.Count != frequenciesHz.Count)
                {
                    throw new ArgumentException(
                        "Cada vetor de contagens por sub-média precisa estar na mesma grade de frequências.",
                        nameof(subAverageBandCounts));
                }

                for (int band = 0; band < counts.Count; band++)
                {
                    if (counts[band] < 0)
                    {
                        throw new ArgumentException(
                            "A contagem de janelas por banda não pode ser negativa.",
                            nameof(subAverageBandCounts));
                    }
                }
            }
        }

        bool calibrated = calibrationPoints is { Count: >= 2 };
        MmmCalibrationState state = calibrated ? MmmCalibrationState.Applied : MmmCalibrationState.None;

        // The sub-averages arrive in dBFS (the accumulator's band power is normalized to the signal's mean square). A
        // known base anchors the tonal mean to dB SPL by the same convention as the level series: dBFS + base.
        double anchorDb = baseOrigin != MmmBaseOrigin.Unknown && baseSplDb is { } anchor ? anchor : 0.0;

        int bandCount = frequenciesHz.Count;
        var meanDb = new double?[bandCount];
        var spreadDb = new double?[bandCount];
        var uncertaintyDb = new double?[bandCount];
        // Null when the caller did not say how many windows each band had: unknown, never zero.
        int[]? validFrames = subAverageBandCounts is null ? null : new int[bandCount];
        for (int band = 0; band < bandCount; band++)
        {
            double frequency = frequenciesHz[band];
            double correction = calibrated ? CorrectionDb(calibrationPoints!, frequency) : 0.0;
            double weightedPower = 0.0;
            long totalWeight = 0;
            int measured = 0;
            double lowest = double.PositiveInfinity;
            double highest = double.NegativeInfinity;
            double sum = 0.0;
            double sumOfSquares = 0.0;
            for (int subIndex = 0; subIndex < subAveragesDb.Count; subIndex++)
            {
                IReadOnlyList<double?> subAverage = subAveragesDb[subIndex];
                if (subAverage[band] is not { } level)
                {
                    continue;
                }

                // −∞ marks a valid sub-average whose linear power measured exactly zero (distinct from null/NaN,
                // which means unmeasured). It enters the linear-mean denominator without polluting dB dispersion.
                bool isZeroPower = double.IsNegativeInfinity(level);
                if (!isZeroPower && !double.IsFinite(level))
                {
                    continue;
                }

                int weight = 1;
                if (subAverageBandCounts is not null)
                {
                    weight = subAverageBandCounts[subIndex][band];
                    if (weight <= 0)
                    {
                        continue;
                    }
                }

                totalWeight += weight;
                if (isZeroPower)
                {
                    continue;
                }

                double corrected = level + correction + anchorDb;
                weightedPower += weight * Math.Pow(10.0, corrected / 10.0);
                sum += corrected;
                sumOfSquares += corrected * corrected;
                lowest = Math.Min(lowest, corrected);
                highest = Math.Max(highest, corrected);
                measured++;
            }

            if (validFrames is not null)
            {
                validFrames[band] = checked((int)totalWeight);
            }

            if (totalWeight == 0)
            {
                continue;
            }

            double meanPower = weightedPower / totalWeight;
            meanDb[band] = meanPower > 0.0 && double.IsFinite(meanPower)
                ? 10.0 * Math.Log10(meanPower)
                : null;
            if (measured >= 2)
            {
                spreadDb[band] = highest - lowest;
                double mean = sum / measured;
                double variance = Math.Max(0.0, (sumOfSquares - measured * mean * mean) / (measured - 1));
                uncertaintyDb[band] = Math.Sqrt(variance / measured);
            }
        }

        var storedDropouts = new List<MmmDropoutDto>(dropouts.Count);
        foreach (MmmDropout dropout in dropouts)
        {
            storedDropouts.Add(new MmmDropoutDto(dropout.StartSample, dropout.LengthSamples, dropout.Reason));
        }

        return new MmmObservation(
            Id: id,
            RoundId: roundId,
            ChannelId: channelId,
            Region: region,
            SampleRateHz: options.SampleRateHz,
            WindowLengthSamples: options.FrameLengthSamples,
            OverlapFraction: options.OverlapFraction,
            AcceptedFrames: acceptedFrames,
            ExcludedFrames: excludedFrames,
            Dropouts: storedDropouts,
            FrequenciesHz: frequenciesHz,
            MeanDb: meanDb,
            SpreadDb: spreadDb,
            UncertaintyDb: uncertaintyDb,
            Unit: unit,
            BaseSplDb: baseOrigin == MmmBaseOrigin.Unknown ? null : baseSplDb,
            BaseOrigin: baseOrigin,
            CalibrationState: state,
            CalibrationPoints: calibrated ? calibrationPoints : null,
            ControlsBefore: controlsBefore,
            ControlsAfter: controlsAfter,
            AcquisitionCondition: acquisitionCondition,
            CreatedUtc: createdUtc,
            LevelSeries: levelSeries,
            ValidFrameCountsByBand: validFrames);
    }

    /// <summary>
    /// The calibration correction at <paramref name="frequencyHz"/>, in dB: linear in frequency between the points,
    /// held at the edges. Zero when the curve has no usable points.
    /// </summary>
    public static double CorrectionDb(IReadOnlyList<MmmCalibrationPoint> calibrationPoints, double frequencyHz)
    {
        ArgumentNullException.ThrowIfNull(calibrationPoints);
        if (calibrationPoints.Count == 0 || !double.IsFinite(frequencyHz) || frequencyHz <= 0.0)
        {
            return 0.0;
        }

        if (frequencyHz <= calibrationPoints[0].FrequencyHz)
        {
            return calibrationPoints[0].Decibels;
        }

        for (int i = 1; i < calibrationPoints.Count; i++)
        {
            if (frequencyHz <= calibrationPoints[i].FrequencyHz)
            {
                MmmCalibrationPoint low = calibrationPoints[i - 1];
                MmmCalibrationPoint high = calibrationPoints[i];
                double span = high.FrequencyHz - low.FrequencyHz;
                if (span <= 0.0)
                {
                    return low.Decibels;
                }

                double fraction = (frequencyHz - low.FrequencyHz) / span;
                return low.Decibels + fraction * (high.Decibels - low.Decibels);
            }
        }

        return calibrationPoints[^1].Decibels;
    }

    /// <summary>
    /// Refuses a calibration curve that cannot be applied: fewer than two points, a frequency that is not a finite
    /// positive number, a decibel that is not finite, or frequencies that do not strictly increase.
    /// </summary>
    /// <param name="calibrationPoints">The curve to check.</param>
    /// <exception cref="ArgumentException">The curve is not usable.</exception>
    public static void ValidateCalibration(IReadOnlyList<MmmCalibrationPoint> calibrationPoints)
    {
        ArgumentNullException.ThrowIfNull(calibrationPoints);
        if (calibrationPoints.Count < 2)
        {
            throw new ArgumentException(
                "A curva de calibração precisa ter pelo menos dois pontos.", nameof(calibrationPoints));
        }

        for (int i = 0; i < calibrationPoints.Count; i++)
        {
            MmmCalibrationPoint point = calibrationPoints[i];
            if (!double.IsFinite(point.FrequencyHz) || point.FrequencyHz <= 0.0)
            {
                throw new ArgumentException(
                    "A calibração tem uma frequência que não é um número finito maior que zero.", nameof(calibrationPoints));
            }

            if (!double.IsFinite(point.Decibels))
            {
                throw new ArgumentException(
                    "A calibração tem uma correção que não é um número finito.", nameof(calibrationPoints));
            }

            if (i > 0 && point.FrequencyHz <= calibrationPoints[i - 1].FrequencyHz)
            {
                throw new ArgumentException(
                    "As frequências da calibração precisam ser estritamente crescentes.", nameof(calibrationPoints));
            }
        }
    }

    /// <summary>
    /// The base change between two rounds of the same channel, when both carry a base: the difference in dB and whether
    /// it exceeds the tolerance. Rounds whose origin is Unknown never compare as a change: there is nothing to compare.
    /// </summary>
    /// <param name="earlier">The earlier observation.</param>
    /// <param name="later">The later observation.</param>
    /// <param name="toleranceDb">How large a difference may be before it is flagged; 1 dB by default.</param>
    /// <exception cref="ArgumentException">The two observations are of different channels.</exception>
    public static MmmBaseChange? BaseChange(MmmObservation earlier, MmmObservation later, double toleranceDb = 1.0)
    {
        ArgumentNullException.ThrowIfNull(earlier);
        ArgumentNullException.ThrowIfNull(later);
        if (!double.IsFinite(toleranceDb) || toleranceDb < 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(toleranceDb));
        }

        if (!string.Equals(earlier.ChannelId, later.ChannelId, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                $"A mudança de base só compara rodadas do mesmo canal ('{earlier.ChannelId}' e '{later.ChannelId}' são diferentes).",
                nameof(later));
        }

        if (earlier.BaseOrigin == MmmBaseOrigin.Unknown || later.BaseOrigin == MmmBaseOrigin.Unknown ||
            earlier.BaseSplDb is not { } from || later.BaseSplDb is not { } to)
        {
            return null;
        }

        double delta = to - from;
        return new MmmBaseChange(
            from,
            to,
            delta,
            Math.Abs(delta) > toleranceDb,
            $"A base SPL mudou de {PtBr.Number(from, 2)} dB para {PtBr.Number(to, 2)} dB entre as rodadas.");
    }
}

/// <summary>A base SPL change between two rounds of the same channel.</summary>
/// <param name="FromDb">The earlier round's base, in dB SPL.</param>
/// <param name="ToDb">The later round's base, in dB SPL.</param>
/// <param name="DeltaDb">The change, in dB.</param>
/// <param name="ExceedsTolerance">The change is larger than the tolerance the caller set.</param>
/// <param name="Message">The change as a sentence, in Portuguese.</param>
public sealed record MmmBaseChange(
    double FromDb,
    double ToDb,
    double DeltaDb,
    bool ExceedsTolerance,
    string Message);
