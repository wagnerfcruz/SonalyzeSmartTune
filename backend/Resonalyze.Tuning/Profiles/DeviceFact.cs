using Resonalyze.Dsp;

namespace Resonalyze.Tuning.Profiles;

/// <summary>How far an electrical-fingerprint model misses the measured response over the band where the response is
/// above −30 dB: magnitude in dB and phase in degrees, RMS and worst case.</summary>
public sealed record FitError(double MagnitudeRmsDb, double MagnitudeMaxDb, double PhaseRmsDeg, double PhaseMaxDeg);

/// <summary>One fact of an effective <see cref="DeviceProfile"/>: its value, how far it is trusted and, for a
/// <see cref="FactStatus.Verified"/> fact, the error of the fit that verified it.</summary>
public sealed record DeviceFact<T>(T Value, FactStatus Status, FitError? Error = null);
