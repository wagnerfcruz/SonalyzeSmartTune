using Resonalyze.Dsp;
using Resonalyze.Tuning.Quality;

namespace Resonalyze.Tuning.Eq;

/// <summary>
/// What a channel's measured response is (T22.1): a loopback-referenced solo, which carries magnitude and phase, or an MMM
/// observation, which is a statistical magnitude and carries neither phase nor an arrival. The distinction is stated in
/// the type rather than left to a comment, because every consumer that needs a complex response must refuse the second
/// one — an MMM average is a power mean over many windows at many microphone positions, so it has no impulse to align.
/// </summary>
public enum ProductEqSourceKind
{
    /// <summary>A capture with a loopback reference: magnitude and phase, and a time axis that can be aligned.</summary>
    ReferencedSolo = 0,

    /// <summary>An MMM observation: the tonal mean of a moving-microphone round, magnitude only.</summary>
    StatisticalMagnitude = 1
}

/// <summary>
/// One channel's measured response as the product EQ reads it (T22.1): the magnitude on a frequency grid, and whatever the
/// measurement also knows about how much of that magnitude is the cabin and how much is the seat — the spatial dispersion
/// and the statistical uncertainty of an MMM round, or the coherence of a referenced solo.
/// </summary>
/// <param name="ChannelId">The channel the response belongs to.</param>
/// <param name="Kind">A referenced solo or an MMM statistical magnitude.</param>
/// <param name="MagnitudeDb">The magnitude in dB, ascending in frequency. Non-finite points are gaps, not readings.</param>
/// <param name="SpreadDb">The spatial dispersion per point, in dB; null when the measurement has none.</param>
/// <param name="UncertaintyDb">The statistical uncertainty per point, in dB; null when the measurement has none.</param>
/// <param name="Coherence">The coherence γ² per point, in [0, 1]; null when the measurement has none.</param>
/// <param name="SampleRateHz">The rate the response was measured at, in Hz; 0 when the caller did not state one.</param>
public sealed record ProductEqSource(
    string ChannelId,
    ProductEqSourceKind Kind,
    IReadOnlyList<SignalPoint> MagnitudeDb,
    IReadOnlyList<SignalPoint>? SpreadDb = null,
    IReadOnlyList<SignalPoint>? UncertaintyDb = null,
    IReadOnlyList<SignalPoint>? Coherence = null,
    int SampleRateHz = 0)
{
    /// <summary>
    /// Always true for an MMM observation and false for a referenced solo: the magnitude of a power mean over positions is
    /// a statistical quantity, and no phase, delay or arrival may be read from it.
    /// </summary>
    public bool IsStatisticalMagnitudeOnly => Kind == ProductEqSourceKind.StatisticalMagnitude;

    /// <summary>
    /// The source an MMM observation gives (T21, T22.1): its tonal mean, its spatial dispersion and its uncertainty, with
    /// the statistical identity carried on the type. The observation's levels are already calibrated once, so nothing
    /// here corrects them again.
    /// </summary>
    /// <param name="observation">The round's observation.</param>
    /// <exception cref="ArgumentNullException"><paramref name="observation"/> is null.</exception>
    /// <exception cref="ArgumentException">The observation's three per-band curves do not agree in length.</exception>
    public static ProductEqSource FromObservation(MmmObservation observation)
    {
        ArgumentNullException.ThrowIfNull(observation);

        IReadOnlyList<double> frequencies = observation.FrequenciesHz;
        if (observation.MeanDb.Count != frequencies.Count)
        {
            throw new ArgumentException(
                "A média MMM não tem um ponto por frequência da grade.", nameof(observation));
        }

        var magnitude = new SignalPoint[frequencies.Count];
        for (int i = 0; i < frequencies.Count; i++)
        {
            magnitude[i] = new SignalPoint(
                frequencies[i],
                observation.MeanDb[i] ?? double.NaN);
        }

        return new ProductEqSource(
            observation.ChannelId,
            ProductEqSourceKind.StatisticalMagnitude,
            Array.AsReadOnly(magnitude),
            SpreadOnHz(frequencies, observation.SpreadDb),
            SpreadOnHz(frequencies, observation.UncertaintyDb),
            Coherence: null,
            SampleRateHz: observation.SampleRateHz);
    }

    /// <summary>The source a loopback-referenced solo's magnitude gives.</summary>
    /// <param name="channelId">The channel the solo was taken on.</param>
    /// <param name="magnitudeDb">The magnitude in dB, ascending in frequency.</param>
    /// <param name="sampleRateHz">The rate the solo was captured at, in Hz.</param>
    /// <param name="coherence">The coherence per point; null when the capture carries none.</param>
    /// <exception cref="ArgumentNullException"><paramref name="magnitudeDb"/> is null.</exception>
    public static ProductEqSource FromReferencedSolo(
        string channelId,
        IReadOnlyList<SignalPoint> magnitudeDb,
        int sampleRateHz = 0,
        IReadOnlyList<SignalPoint>? coherence = null) =>
        new(channelId, ProductEqSourceKind.ReferencedSolo, magnitudeDb, Coherence: coherence, SampleRateHz: sampleRateHz);

    private static IReadOnlyList<SignalPoint>? SpreadOnHz(
        IReadOnlyList<double> frequencies,
        IReadOnlyList<double?> values)
    {
        if (values.Count != frequencies.Count)
        {
            return null;
        }

        var points = new SignalPoint[frequencies.Count];
        for (int i = 0; i < frequencies.Count; i++)
        {
            points[i] = new SignalPoint(frequencies[i], values[i] ?? double.NaN);
        }

        return Array.AsReadOnly(points);
    }
}
