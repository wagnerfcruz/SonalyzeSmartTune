using System.Numerics;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;

namespace Resonalyze.Tuning.Fingerprint;

/// <summary>One rotation the engine may propose: the angle, the filter the profile's verified law realizes it as, and the
/// group delay it costs below 200 Hz (Req. 12.7, 14.10, 22.6).</summary>
/// <param name="Degrees">The angle, a multiple of the profile's rotation step.</param>
/// <param name="ReferenceHz">The crossover the angle is stated at.</param>
/// <param name="Filter">The all-pass the law realizes it as; null for a law that rotates without a filter.</param>
/// <param name="CostMs">The mean group delay the filter adds between 20 and 200 Hz, in ms.</param>
/// <param name="HasPhasor">True for a law that rotates without a filter: the choice applies its phasor and costs no group
/// delay, so <paramref name="Filter"/> is null and <paramref name="CostMs"/> zero while the choice is still realizable.</param>
public sealed record RotationChoice(
    double Degrees, double ReferenceHz, AllPassSpec? Filter, double CostMs, bool HasPhasor = false)
{
    /// <summary>True when the choice can be dialled: an all-pass filter, or a constant-angle law's phasor.</summary>
    public bool IsRealizable => Filter is not null || HasPhasor;

    /// <summary>The angle alone, without a filter or a cost: what the user typed before the law was applied.</summary>
    public static RotationChoice Of(double degrees) => new(degrees, 0.0, null, 0.0, HasPhasor: false);

    /// <summary>The complex factor the choice applies at <paramref name="frequencyHz"/>, by the law that produced it.</summary>
    /// <param name="law">The verified law the choice came from.</param>
    /// <param name="frequencyHz">The frequency.</param>
    /// <param name="processorSampleRateHz">The rate the filters run at.</param>
    /// <exception cref="ArgumentNullException"><paramref name="law"/> is null.</exception>
    public Complex Response(IPhaseRotationLaw law, double frequencyHz, int processorSampleRateHz) =>
        law.Response(Degrees, ReferenceHz, frequencyHz, processorSampleRateHz);
}

/// <summary>One all-pass the engine may propose (Req. 12.7): its setting, the filter it becomes and its cost below
/// 200 Hz.</summary>
/// <param name="Setting">Order, corner and Q as the project stores them.</param>
/// <param name="Filter">The all-pass itself; null when the setting is not realizable.</param>
/// <param name="CostMs">The mean group delay between 20 and 200 Hz, in ms.</param>
public sealed record AllPassChoice(AllPassSetting Setting, AllPassSpec? Filter, double CostMs);

/// <summary>
/// The rule of Req. 12.7 for the engine and the fine-tune tool: a rotation or an all-pass is only ever offered when the
/// profile's corresponding law is verified by the electrical fingerprint, every angle is a multiple of the profile's
/// rotation step, and every choice carries the group delay it costs below 200 Hz (Req. 14.10, 22.6). A profile whose law
/// is unverified gets an empty list, not an assumed one.
/// </summary>
public static class PhaseControlPolicy
{
    /// <summary>The cost of a rotation is read between these frequencies (Req. 12.7, 14.10).</summary>
    public const double CostLowHz = 20.0;
    public const double CostHighHz = 200.0;

    /// <summary>The 180° at 500 Hz of the design: 2/(Q·ω₀) ≈ 0.64 ms below 200 Hz.</summary>
    private const int CostSteps = 64;

    /// <summary>True when a rotation may be proposed: the profile has phase control and its law is verified (Req. 12.7).</summary>
    public static bool CanProposeRotation(DeviceProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.CanProposeRotation;
    }

    /// <summary>True when an all-pass may be proposed: the profile has the control and its law is verified (Req. 12.7).</summary>
    public static bool CanProposeAllPass(DeviceProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.CanProposeAllPass;
    }

    /// <summary>
    /// The rotations the engine may try at <paramref name="referenceHz"/>: every angle on the profile's rotation step from
    /// one step up to a full turn less one, each realized by the profile's verified law. Empty when the law is not
    /// verified, so an unverified unit never gets a candidate with a rotation (Req. 12.7).
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="profile"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The reference frequency is not positive.</exception>
    public static IReadOnlyList<RotationChoice> RotationChoices(DeviceProfile profile, double referenceHz)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (!(double.IsFinite(referenceHz) && referenceHz > 0.0))
        {
            throw new ArgumentOutOfRangeException(
                nameof(referenceHz), referenceHz, "A frequência de referência da rotação precisa ser positiva.");
        }
        if (!profile.CanProposeRotation || profile.RotationLaw.Value is not { } fact)
        {
            return Array.Empty<RotationChoice>();
        }

        IPhaseRotationLaw law = PhaseRotationLaws.FromFact(fact);
        double step = profile.RotationStepDegrees.Value;
        if (!(double.IsFinite(step) && step > 0.0))
        {
            return Array.Empty<RotationChoice>();
        }

        int processorRate = profile.Grid.ProcessorSampleRateHz;
        var choices = new List<RotationChoice>();
        for (double degrees = step; degrees < 360.0; degrees += step)
        {
            double angle = Math.Round(degrees, 6, MidpointRounding.AwayFromZero);

            // A law that rotates without a filter (a constant angle) delivers its angle with a phasor and costs no group
            // delay; the choice carries it as such. A law that must realize an all-pass and cannot (a first-order law asked
            // for 180° or more) has no filter to dial: the candidate is excluded rather than offered at 0° or with a zero
            // cost it does not have (Req. 12.7).
            if (law is ConstantLaw)
            {
                choices.Add(new RotationChoice(angle, referenceHz, Filter: null, CostMs: 0.0, HasPhasor: true));
                continue;
            }

            AllPassSpec? filter = law.Realize(angle, referenceHz, processorRate);
            if (filter is not { } spec)
            {
                continue;
            }

            choices.Add(new RotationChoice(angle, referenceHz, spec, CostMs(spec, processorRate), HasPhasor: false));
        }

        return Array.AsReadOnly(choices.ToArray());
    }

    /// <summary>
    /// The all-pass settings the engine may try at <paramref name="referenceHz"/>: each order the profile's law states,
    /// at the dialled corner and the law's own corner scale. Empty when the law is not verified (Req. 12.7).
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="profile"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The reference frequency is not positive.</exception>
    public static IReadOnlyList<AllPassChoice> AllPassChoices(DeviceProfile profile, double referenceHz)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (!(double.IsFinite(referenceHz) && referenceHz > 0.0))
        {
            throw new ArgumentOutOfRangeException(
                nameof(referenceHz), referenceHz, "A frequência de referência do all-pass precisa ser positiva.");
        }
        if (!profile.CanProposeAllPass || profile.AllPassLaw.Value is not { } law)
        {
            return Array.Empty<AllPassChoice>();
        }

        int processorRate = profile.Grid.ProcessorSampleRateHz;
        double corner = Math.Min(referenceHz * law.FrequencyScale, processorRate * 0.45);
        var setting = new AllPassSetting(law.Order, corner, law.Order == 1 ? 1.0 : law.QDefault);
        var spec = new AllPassSpec(
            law.Order == 1 ? AllPassType.FirstOrder : AllPassType.SecondOrder,
            setting.FrequencyHz,
            setting.Q);

        return Array.AsReadOnly(new[] { new AllPassChoice(setting, spec, CostMs(spec, processorRate)) });
    }

    /// <summary>
    /// The mean group delay of <paramref name="filter"/> between <see cref="CostLowHz"/> and <see cref="CostHighHz"/>, in
    /// ms: what a rotation or an all-pass costs the bass, which is what decides whether it is worth proposing
    /// (Req. 12.7, 14.10).
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="filter"/> is null.</exception>
    public static double CostMs(AllPassSpec filter, int processorSampleRateHz)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (processorSampleRateHz <= 0)
        {
            return 0.0;
        }

        // The average is taken on the logarithmic frequency axis, where a decade of bass carries the same weight as the
        // octave above it — the region the group delay actually reaches into.
        double ratio = Math.Pow(CostHighHz / CostLowHz, 1.0 / CostSteps);
        double sum = 0.0;
        double hz = CostLowHz;
        for (int i = 0; i <= CostSteps; i++)
        {
            sum += AllPassFilter.GroupDelaySeconds(filter, hz, processorSampleRateHz);
            hz *= ratio;
        }

        double mean = sum / (CostSteps + 1) * 1000.0;
        return double.IsFinite(mean) ? mean : 0.0;
    }

    /// <summary>
    /// The response of a chain with a rotation realized by <paramref name="law"/>, on <paramref name="frequencies"/>: the
    /// same factors <see cref="Resonalyze.Tuning.Quality.ChainDeembedder"/> applies, with the rotation taken from the law
    /// instead of the app's own model of the control. Used by the simulator so a verified law is the one the engine
    /// predicts with (Req. 12.7).
    /// </summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static Complex[] ChainResponse(
        IReadOnlyList<double> frequencies,
        DeclaredChain chain,
        int processorSampleRateHz,
        IPhaseRotationLaw law)
    {
        ArgumentNullException.ThrowIfNull(frequencies);
        ArgumentNullException.ThrowIfNull(chain);
        ArgumentNullException.ThrowIfNull(law);

        Complex[] response = Resonalyze.Tuning.Quality.ChainDeembedder.ChainResponse(
            frequencies, chain with { RotationDegrees = null }, processorSampleRateHz);

        if (chain.RotationDegrees is { } degrees && degrees > 0.0 && chain.RotationReferenceHz > 0.0)
        {
            for (int i = 0; i < response.Length; i++)
            {
                response[i] *= law.Response(degrees, chain.RotationReferenceHz, frequencies[i], processorSampleRateHz);
            }
        }

        return response;
    }
}
