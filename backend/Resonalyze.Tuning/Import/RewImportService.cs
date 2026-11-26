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

/// <summary>Imports an acoustic REW export onto the destination round's loopback time base.</summary>
public static class RewImportService
{
    public static RewImportResult Import(string text, RewImportRequest request, RoundContext round)
    {
        if (!RewImpulseResponseTextFile.TryParse(text, out var file, out _, out RewImportProblem problem))
        {
            return new(null, RewImportMessages.FromParser(problem));
        }

        return Import(file!, request, round);
    }

    public static async ValueTask<RewImportResult> ImportAsync(
        Stream text, RewImportRequest request, RoundContext round, CancellationToken cancellationToken = default)
    {
        RewImpulseParseResult parsed = await RewImpulseResponseTextFile.ParseAsync(text, cancellationToken)
            .ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return parsed.File is { } file
            ? Import(file, request, round)
            : new(null, RewImportMessages.FromParser(parsed.Code));
    }

    private static RewImportResult Import(RewImpulseResponseTextFile file, RewImportRequest request, RoundContext round)
    {
        if (!file.IsLoopbackReferenced)
        {
            return new(null, RewImportMessages.NoLoopback);
        }

        if (file.SampleRate != round.SampleRateHz)
        {
            return new(null, RewImportMessages.RateMismatch(file.SampleRate, round.SampleRateHz));
        }

        double timingOffset = request.TimingOffsetSeconds;
        if (!double.IsFinite(timingOffset))
        {
            return new(null, RewImportMessages.InvalidTimingOffset);
        }

        // A positive offset in REW's convention moves the imported arrival later.
        double maxDisplacement = file.ImpliedArrivalSamples / file.SampleRate;
        if (timingOffset < -maxDisplacement)
        {
            return new(null, RewImportMessages.ArrivalBeforeReference(maxDisplacement));
        }

        double referenceIndex = file.ReferenceIndexWithOffset(timingOffset);
        if (referenceIndex < 0 || referenceIndex >= file.Samples.Length)
        {
            return new(null, RewImportMessages.FromParser(RewImportProblem.TimeZeroOutsideBuffer));
        }

        double arrivalSamples = Math.Max(0, file.ArrivalSamplesWithOffset(timingOffset));
        double[] impulse = file.ToLoopbackReferencedImpulseResponse(timingOffset);
        double nyquist = file.SampleRate / 2.0;
        double high = Math.Min(file.HighFrequencyHz ?? nyquist, nyquist);
        double low = file.LowFrequencyHz is { } lowHz && lowHz < high ? lowHz : 0;

        return new(new RewImportedCapture(
            request, round.RoundId, file.MeasurementName, file.SampleRate, impulse, arrivalSamples,
            (int)Math.Round(arrivalSamples) % impulse.Length, low, high), null);
    }
}
