using Resonalyze.Dsp;
using Resonalyze.Tuning.Distortion;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Import;

public sealed record RewImportRequest(
    string ChannelId,
    ChannelRole Role,
    ChannelSide Side,
    string PointId,
    double TimingOffsetSeconds = 0);

public sealed record RoundContext(string RoundId, int SampleRateHz);

public sealed record RewImportedCapture(
    RewImportRequest Request,
    string RoundId,
    string? MeasurementName,
    int SampleRateHz,
    double[] ImpulseResponse,
    double ArrivalSamples,
    int PeakIndex,
    double LowFrequencyHz,
    double HighFrequencyHz)
{
    public CaptureSource Source => CaptureSource.Rew;
    public bool HasLoopbackReference => true;
    public double[]? Coherence => null;
    public DistortionRecord? Distortion => null;
    public bool CalibrationApplied => false;
}

public sealed record RewImportResult(RewImportedCapture? Capture, RewImportFailure? Failure);

/// <summary>Imports an acoustic REW response onto the destination round's loopback time base.</summary>
/// <remarks>
/// The T7 text export and the T24 live local API both end here, through <see cref="RewImpulseResponseData"/>: the same
/// refusals (no loopback reference, a windowed or minimum-phase view, a rate that differs from the round's) and the same
/// normalization (the absolute time base taken out with an exact fractional shift, the arrival kept fractional) apply to
/// both carriers, so a measurement read over the API and the same measurement exported as text import identically.
/// </remarks>
public static class RewImportService
{
    public static RewImportResult Import(string text, RewImportRequest request, RoundContext round)
    {
        if (!RewImpulseResponseTextFile.TryParse(text, out var file, out _, out RewImportProblem problem))
        {
            return new(null, RewImportMessages.FromParser(problem));
        }

        return Import(file!.ToData(), request, round);
    }

    public static async ValueTask<RewImportResult> ImportAsync(
        Stream text, RewImportRequest request, RoundContext round, CancellationToken cancellationToken = default)
    {
        RewImpulseParseResult parsed = await RewImpulseResponseTextFile.ParseAsync(text, cancellationToken)
            .ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return parsed.File is { } file
            ? Import(file.ToData(), request, round)
            : new(null, RewImportMessages.FromParser(parsed.Code));
    }

    /// <summary>
    /// Imports a response already read out of its carrier, whatever the carrier was. The refusals that the text export
    /// carries in its notes — a windowed view, the minimum-phase version, no loopback reference — are applied here too, so
    /// the live API cannot slip past a rule the file path enforces.
    /// </summary>
    public static RewImportResult Import(RewImpulseResponseData data, RewImportRequest request, RoundContext round)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(round);

        if (data.IsWindowed)
        {
            return new(null, RewImportMessages.FromParser(RewImportProblem.WindowApplied));
        }

        if (data.IsMinimumPhase)
        {
            return new(null, RewImportMessages.FromParser(RewImportProblem.MinimumPhase));
        }

        if (!data.IsLoopbackReferenced)
        {
            return new(null, RewImportMessages.NoLoopback);
        }

        if (data.SampleRateHz != round.SampleRateHz)
        {
            return new(null, RewImportMessages.RateMismatch(data.SampleRateHz, round.SampleRateHz));
        }

        double timingOffset = request.TimingOffsetSeconds;
        if (!double.IsFinite(timingOffset))
        {
            return new(null, RewImportMessages.InvalidTimingOffset);
        }

        double[] samples = data.Samples;
        if (samples.Length == 0)
        {
            return new(null, RewImportMessages.FromParser(RewImportProblem.Empty));
        }

        // A positive offset in REW's convention moves the imported arrival later.
        double maxDisplacement = data.ImpliedArrivalSamples / data.SampleRateHz;
        if (timingOffset < -maxDisplacement)
        {
            return new(null, RewImportMessages.ArrivalBeforeReference(maxDisplacement));
        }

        double referenceIndex = data.ReferenceIndexWithOffset(timingOffset);
        if (referenceIndex < 0 || referenceIndex >= samples.Length)
        {
            return new(null, RewImportMessages.FromParser(RewImportProblem.TimeZeroOutsideBuffer));
        }

        double arrivalSamples = Math.Max(0, data.ArrivalSamplesWithOffset(timingOffset));
        double[] impulse = data.ToLoopbackReferencedImpulseResponse(timingOffset);
        double nyquist = data.SampleRateHz / 2.0;
        double high = Math.Min(data.HighFrequencyHz ?? nyquist, nyquist);
        double low = data.LowFrequencyHz is { } lowHz && lowHz < high ? lowHz : 0;

        return new(new RewImportedCapture(
            request, round.RoundId, data.MeasurementName, data.SampleRateHz, impulse, arrivalSamples,
            (int)Math.Round(arrivalSamples) % impulse.Length, low, high), null);
    }
}
