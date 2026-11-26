using System.Text.Json;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Profiles;

namespace Resonalyze.Tuning.Projects;

/// <summary>The car's processor profile as the project stores it: the catalog preset, the facts with their status
/// (Req. 1.6, 1.7) and the last electrical-fingerprint report.</summary>
/// <param name="PresetId">A <see cref="DspProcessorCatalog"/> id, e.g. <c>steg-ss-dsp12</c>.</param>
/// <param name="Facts">By <see cref="DeviceFactKeys"/> key. User-provided and verified facts override the catalog. An
/// unverified entry is informational only: the catalog answers for unverified facts, and
/// <see cref="ProfileOverrides.From"/> skips them.</param>
/// <param name="Fingerprint">The last electrical-fingerprint report; null until the fingerprint has run.</param>
public sealed record ProfileState(
    string PresetId,
    IReadOnlyDictionary<string, FactState> Facts,
    FingerprintReport? Fingerprint);

/// <summary>One stored fact of the profile.</summary>
/// <param name="Value">The value as JSON, in the shape <see cref="DeviceFactValues"/> reads: a number, a flag, a list of
/// filter families with their slopes, or an object such as <c>{"minDb": -20, "maxDb": 0, "stepDb": 0.5}</c>. JSON null
/// stands for a law that nobody stated or fitted yet.</param>
/// <param name="Status">How far the value is trusted.</param>
/// <param name="Error">The error of the fit that verified the value; null unless <paramref name="Status"/> is
/// <see cref="FactStatus.Verified"/>.</param>
public sealed record FactState(JsonElement Value, FactStatus Status, FitError? Error);
