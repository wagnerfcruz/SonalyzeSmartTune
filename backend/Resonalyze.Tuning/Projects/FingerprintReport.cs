using System.Text.Json;
using Resonalyze.Tuning.Profiles;

namespace Resonalyze.Tuning.Projects;

/// <summary>The last electrical-fingerprint run as the project stores it (Req. 12): for each test setting dialled on the
/// DSP, the model that best explains the electrical capture and its error. The project keeps it so the best hypothesis
/// and its error stay visible for a fact that stays unverified (Req. 12.6).</summary>
/// <param name="CreatedUtc">When the fit ran, in UTC.</param>
/// <param name="Fits">One entry per fitted test setting, in plan order.</param>
public sealed record FingerprintReport(DateTimeOffset CreatedUtc, IReadOnlyList<FingerprintFit> Fits);

/// <summary>The fit of one fingerprint test setting (Req. 12.2–12.4).</summary>
/// <param name="TestId">The fingerprint-plan entry the fit belongs to.</param>
/// <param name="FactKey">The profile fact the fit informs, usually a <see cref="DeviceFactKeys"/> key such as
/// <c>rotationLaw</c>.</param>
/// <param name="Nominal">The setting dialled on the DSP, as JSON.</param>
/// <param name="BestHypothesis">The model that best explains the capture, as JSON.</param>
/// <param name="Error">The model's error over the band where the response is above −30 dB.</param>
/// <param name="Verified">The error is within 0.5 dB RMS and 5° RMS, so the fit verified the fact (Req. 12.5).</param>
/// <param name="Message">The outcome for the user, in Portuguese.</param>
public sealed record FingerprintFit(
    string TestId,
    string FactKey,
    JsonElement Nominal,
    JsonElement BestHypothesis,
    FitError Error,
    bool Verified,
    string Message);
