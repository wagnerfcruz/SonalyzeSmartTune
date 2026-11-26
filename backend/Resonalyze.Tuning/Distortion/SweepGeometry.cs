using Resonalyze.Dsp;

namespace Resonalyze.Tuning.Distortion;

/// <summary>
/// The geometry of the sweep that produced a native capture (Req. 8.1): the band it actually played, the rate it played
/// at and how far the flat envelope reaches. It is what <see cref="EssSweepMetadata"/> needs, minus the peak index, which
/// only the deconvolution knows.
/// </summary>
/// <param name="StartFrequencyHz">Low edge of the sweep, as the generator achieved it.</param>
/// <param name="EndFrequencyHz">High edge of the sweep, as the generator achieved it.</param>
/// <param name="DurationSeconds">Played duration of one sweep.</param>
/// <param name="SampleRate">Rate the sweep was played and captured at.</param>
/// <param name="SweepSampleCount">Samples in one sweep run.</param>
/// <param name="FullAmplitudeLowFrequencyHz">Where the fade-in ends; null when unknown, read as flat to the start.</param>
/// <param name="FullAmplitudeEndFrequencyHz">Where the fade-out begins; above it a harmonic product reads low.</param>
public sealed record SweepGeometry(
    double StartFrequencyHz,
    double EndFrequencyHz,
    double DurationSeconds,
    int SampleRate,
    int SweepSampleCount,
    double? FullAmplitudeLowFrequencyHz = null,
    double? FullAmplitudeEndFrequencyHz = null)
{
    /// <summary>The geometry the harmonic analysis reads, anchored at the peak of the deconvolution.</summary>
    public EssSweepMetadata ToMetadata(int deconvolutionPeakIndex) =>
        new(
            StartFrequencyHz,
            EndFrequencyHz,
            DurationSeconds,
            SampleRate,
            SweepSampleCount,
            deconvolutionPeakIndex,
            FullAmplitudeEndFrequencyHz);

    /// <summary>The geometry of a generated exponential sweep, at the rate it was actually played.</summary>
    /// <param name="spec">The resolved sweep geometry of the generator.</param>
    /// <param name="sampleRate">The capture's true rate, which may differ slightly from the requested one.</param>
    public static SweepGeometry FromSweepSpec(ExpSweepSpecLike spec, int sampleRate)
    {
        ArgumentNullException.ThrowIfNull(spec);
        if (sampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate));
        }

        return new SweepGeometry(
            spec.LowFrequencyHz,
            Math.Min(spec.HighFrequencyHz, sampleRate / 2.0),
            spec.DurationSeconds,
            sampleRate,
            spec.SampleCount,
            spec.FullAmplitudeLowFrequencyHz,
            spec.FullAmplitudeHighFrequencyHz);
    }
}

/// <summary>
/// The part of a sweep specification the tuning services read. A plain record rather than the generator's own type keeps
/// <c>Resonalyze.Tuning</c> free of the API project, where the sweep generator lives.
/// </summary>
/// <param name="LowFrequencyHz">Achieved low edge.</param>
/// <param name="HighFrequencyHz">Achieved high edge.</param>
/// <param name="SampleCount">Samples of one run.</param>
/// <param name="DurationSeconds">Played duration.</param>
/// <param name="FullAmplitudeLowFrequencyHz">Where the fade-in ends.</param>
/// <param name="FullAmplitudeHighFrequencyHz">Where the fade-out begins.</param>
public sealed record ExpSweepSpecLike(
    double LowFrequencyHz,
    double HighFrequencyHz,
    int SampleCount,
    double DurationSeconds,
    double FullAmplitudeLowFrequencyHz,
    double FullAmplitudeHighFrequencyHz);
