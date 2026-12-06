using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Verification;

/// <summary>
/// One variant as the A/B panel offers it (Req. 23.4, 25.6): how much its level has to be cut so a listener hears all of
/// them at the same loudness, and what is left of the difference after that cut. The trim is on the profile's gain step and
/// is never a boost; the residual is what the step's quantisation could not remove.
/// </summary>
/// <param name="VariantId">The variant's id, as the project stores it.</param>
/// <param name="Name">The name the user reads.</param>
/// <param name="BaseConfigVersionId">The configuration version the variant is based on (Req. 16.9).</param>
/// <param name="LevelDb">The variant's own 1/f level in 100 Hz–10 kHz, the median over the microphone points, in dB.</param>
/// <param name="TrimDb">The level cut applied to it, in dB: a multiple of the profile's gain step and ≤ 0.</param>
/// <param name="ResidualDb">
/// The difference of its levelled level from the quietest variant's, in dB; at most half the gain step when the cut fits the
/// profile's gain range.
/// </param>
/// <param name="Clamped">
/// True when the cut the levelling needed is deeper than the profile's gain range allows, so the trim stopped at the range's
/// floor and the residual is larger than half the step.
/// </param>
public sealed record AbVariant(
    string VariantId,
    string Name,
    string BaseConfigVersionId,
    double LevelDb,
    double TrimDb,
    double ResidualDb,
    bool Clamped)
{
    /// <summary>The level the variant reads after its trim, in dB.</summary>
    public double LevelledLevelDb => LevelDb + TrimDb;
}