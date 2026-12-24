using System.Numerics;
using Resonalyze.Dsp;

namespace Resonalyze.Tuning.Fingerprint;

/// <summary>
/// How a device turns a phase-rotation angle into a filter (Req. 12.3, 12.7): the abstraction the simulator publishes a
/// chain through, so a rotation is realized with the law the electrical fingerprint verified for this unit rather than
/// with an assumed one. <see cref="Realize"/> is the filter the device dials; <see cref="Response"/> is what that filter
/// does at one frequency, and is the only form a law without a filter (a constant angle) can take.
/// </summary>
public interface IPhaseRotationLaw
{
    /// <summary>The law as <see cref="Resonalyze.Tuning.Profiles.DeviceProfile"/> stores it.</summary>
    RotationLawFact Fact { get; }

    /// <summary>The all-pass this device realizes for <paramref name="degrees"/> at <paramref name="referenceHz"/>, or null
    /// when the law is transparent or realizes the angle without a filter.</summary>
    AllPassSpec? Realize(double degrees, double referenceHz, int processorSampleRateHz);

    /// <summary>The complex factor the law applies at <paramref name="frequencyHz"/>.</summary>
    Complex Response(double degrees, double referenceHz, double frequencyHz, int processorSampleRateHz) =>
        Realize(degrees, referenceHz, processorSampleRateHz) is { } spec
            ? AllPassFilter.Response(spec, frequencyHz, processorSampleRateHz)
            : Complex.One;

    /// <summary>
    /// The biquad sections the law realizes, built ONCE so a fit can evaluate hundreds of frequencies without rebuilding
    /// every coefficient at each one. Empty for a law that rotates without a filter or is transparent.
    /// </summary>
    IReadOnlyList<BiquadCoefficients> Sections(double degrees, double referenceHz, int processorSampleRateHz) =>
        Realize(degrees, referenceHz, processorSampleRateHz) is { } spec
            ? AllPassFilter.BuildSections(spec, processorSampleRateHz)
            : Array.Empty<BiquadCoefficients>();
}

/// <summary>One Q = 1 second-order all-pass whose corner is solved so the angle lands on the channel's crossover
/// (Req. 12.8): the Helix law, delegating to <see cref="PhaseRotationControl"/> so the simulation and the app's own model
/// of the control never disagree.</summary>
public sealed class HelixLaw : IPhaseRotationLaw
{
    public static HelixLaw Instance { get; } = new();

    public RotationLawFact Fact { get; } = new(
        RotationLawKind.AllPassAtReference,
        AllPassOrder: 2,
        Q: PhaseRotationControl.SectionQ,
        RotationReference.ChannelCrossover,
        FixedReferenceHz: null);

    public AllPassSpec? Realize(double degrees, double referenceHz, int processorSampleRateHz) =>
        PhaseRotationControl.Realize(new PhaseRotationSpec(degrees, referenceHz), processorSampleRateHz);
}

/// <summary>An all-pass of <paramref name="order"/> and <paramref name="q"/> whose corner is solved so its angle lands on
/// the reference frequency; Q = 1 order 2 is the Helix law, which is how the fingerprint also models a unit that differs
/// from it only in Q (Req. 12.3).</summary>
public sealed class AllPassAtReferenceLaw : IPhaseRotationLaw
{
    /// <param name="order">1 or 2.</param>
    /// <param name="q">Second-order only; the first order has no Q.</param>
    /// <exception cref="ArgumentOutOfRangeException">The order is not 1 or 2, or Q is not positive.</exception>
    public AllPassAtReferenceLaw(int order, double q)
    {
        if (order is not (1 or 2))
        {
            throw new ArgumentOutOfRangeException(nameof(order), order, "A lei de rotação precisa de um all-pass de ordem 1 ou 2.");
        }
        if (!(double.IsFinite(q) && q > 0.0))
        {
            throw new ArgumentOutOfRangeException(nameof(q), q, "O Q da lei de rotação precisa ser positivo.");
        }

        Order = order;
        Q = order == 1 ? 1.0 : q;
        Fact = new RotationLawFact(RotationLawKind.AllPassAtReference, order, Q, RotationReference.ChannelCrossover, null);
    }

    public int Order { get; }

    public double Q { get; }

    public RotationLawFact Fact { get; }

    public AllPassSpec? Realize(double degrees, double referenceHz, int processorSampleRateHz)
    {
        if (!(degrees > 0.0) || !(referenceHz > 0.0))
        {
            return null;
        }

        double corner = RotationMath.SolveCornerHz(Order, Q, degrees, referenceHz, processorSampleRateHz);
        return double.IsFinite(corner) && corner > 0.0
            ? new AllPassSpec(Order == 1 ? AllPassType.FirstOrder : AllPassType.SecondOrder, corner, Q)
            : null;
    }
}

/// <summary>A rotation whose angle is stated at a fixed device frequency, whatever the channel's crossover: the corner is
/// solved so the angle lands on <paramref name="fixedReferenceHz"/> (Req. 12.3).</summary>
public sealed class FixedReferenceLaw : IPhaseRotationLaw
{
    /// <exception cref="ArgumentOutOfRangeException">The order, Q or frequency is out of range.</exception>
    public FixedReferenceLaw(int order, double q, double fixedReferenceHz)
    {
        if (order is not (1 or 2))
        {
            throw new ArgumentOutOfRangeException(nameof(order), order, "A lei de rotação precisa de um all-pass de ordem 1 ou 2.");
        }
        if (!(double.IsFinite(q) && q > 0.0))
        {
            throw new ArgumentOutOfRangeException(nameof(q), q, "O Q da lei de rotação precisa ser positivo.");
        }
        if (!(double.IsFinite(fixedReferenceHz) && fixedReferenceHz > 0.0))
        {
            throw new ArgumentOutOfRangeException(
                nameof(fixedReferenceHz), fixedReferenceHz, "A referência fixa da lei de rotação precisa ser positiva.");
        }

        Order = order;
        Q = order == 1 ? 1.0 : q;
        FixedReferenceHz = fixedReferenceHz;
        Fact = new RotationLawFact(
            RotationLawKind.FixedReference, order, Q, RotationReference.FixedFrequency, fixedReferenceHz);
    }

    public int Order { get; }

    public double Q { get; }

    public double FixedReferenceHz { get; }

    public RotationLawFact Fact { get; }

    public AllPassSpec? Realize(double degrees, double referenceHz, int processorSampleRateHz)
    {
        if (!(degrees > 0.0))
        {
            return null;
        }

        double corner = RotationMath.SolveCornerHz(Order, Q, degrees, FixedReferenceHz, processorSampleRateHz);
        return double.IsFinite(corner) && corner > 0.0
            ? new AllPassSpec(Order == 1 ? AllPassType.FirstOrder : AllPassType.SecondOrder, corner, Q)
            : null;
    }
}

/// <summary>A rotation applied as the same angle at every frequency, which no all-pass realizes: the law a unit that
/// rotates in the frequency domain follows (Req. 12.3). <see cref="Realize"/> is null and <see cref="Response"/> is the
/// constant factor.</summary>
public sealed class ConstantLaw : IPhaseRotationLaw
{
    public static ConstantLaw Instance { get; } = new();

    public RotationLawFact Fact { get; } = new(
        RotationLawKind.Constant, AllPassOrder: 1, Q: 1.0, RotationReference.ChannelCrossover, FixedReferenceHz: null);

    public AllPassSpec? Realize(double degrees, double referenceHz, int processorSampleRateHz) => null;

    public Complex Response(double degrees, double referenceHz, double frequencyHz, int processorSampleRateHz)
    {
        if (!(degrees > 0.0))
        {
            return Complex.One;
        }

        double radians = degrees * Math.PI / 180.0;
        if (frequencyHz == 0.0)
        {
            return new Complex(Math.Cos(radians), 0.0);
        }

        return Complex.FromPolarCoordinates(1.0, frequencyHz > 0.0 ? -radians : radians);
    }
}

/// <summary>
/// The law an UNVERIFIED profile yields: it realizes no angle and applies no phasor, so a chain that dials a rotation cannot
/// be simulated with it (Req. 12.7). It is not the Helix model — an assumed law would predict a filter the unit may not run,
/// which is exactly what an unverified fact forbids.
/// </summary>
public sealed class UnverifiedLaw : IPhaseRotationLaw
{
    public static UnverifiedLaw Instance { get; } = new();

    public RotationLawFact Fact { get; } = new(
        RotationLawKind.Constant, AllPassOrder: 1, Q: 1.0, RotationReference.ChannelCrossover, FixedReferenceHz: null);

    public AllPassSpec? Realize(double degrees, double referenceHz, int processorSampleRateHz) => null;
}

/// <summary>Builds the law a profile states (Req. 12.7): a verified <see cref="RotationLawFact"/> becomes the
/// <see cref="IPhaseRotationLaw"/> the simulator drives; a null fact falls back to <see cref="HelixLaw"/>, which is what
/// an unverified unit is assumed to do.</summary>
public static class PhaseRotationLaws
{
    // Only the constant law can rotate without a physical section. A fixed reference
    // belongs to the device and does not require a crossover on the channel.
    internal static AllPassSpec? ResolveSection(
        IPhaseRotationLaw law, double degrees, double referenceHz, int processorRate)
    {
        if (degrees == 0.0) return null;
        if (!double.IsFinite(degrees) || degrees < 0)
            throw new ArgumentOutOfRangeException(nameof(degrees));
        if (law is ConstantLaw) return null;
        if (law is FixedReferenceLaw fixedLaw) referenceHz = fixedLaw.FixedReferenceHz;
        if (!double.IsFinite(referenceHz) || referenceHz <= 0)
            throw new ArgumentOutOfRangeException(nameof(referenceHz));

        return law.Realize(degrees, referenceHz, processorRate)
            ?? throw new ArgumentException("A lei do perfil não realiza a rotação solicitada.", nameof(degrees));
    }

    /// <summary>
    /// A stable string naming the rotation law a capture was realized with, from the law's OWN PARAMETERS: two verified
    /// laws with different order, Q or reference are different revisions, and a capture compensated with one must not be
    /// divided with the other (Req. 11.12, 12.7). The status alone ("Verified") would name both identically.
    /// </summary>
    /// <param name="fact">The profile's rotation-law fact; null when nobody stated or fitted one.</param>
    /// <param name="status">How far the fact is trusted.</param>
    public static string RevisionOf(RotationLawFact? fact, FactStatus status)
    {
        if (fact is null)
        {
            return status.ToString();
        }

        string reference = fact.Reference == RotationReference.FixedFrequency
            ? string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"fixed:{fact.FixedReferenceHz?.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) ?? "?"}")
            : "crossover";
        return string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"{status}:{fact.Kind}:ap{fact.AllPassOrder}:q{fact.Q.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)}:{reference}");
    }

    /// <summary>The revision of a profile's rotation law, from its fact and status.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="profile"/> is null.</exception>
    public static string RevisionOf(Resonalyze.Tuning.Profiles.DeviceProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return RevisionOf(profile.RotationLaw.Value, profile.RotationLaw.Status);
    }

    /// <exception cref="ArgumentOutOfRangeException">The fact names values the law cannot take, with the reason in
    /// Portuguese.</exception>
    public static IPhaseRotationLaw FromFact(RotationLawFact? fact)
    {
        if (fact is null)
        {
            return HelixLaw.Instance;
        }

        return fact.Kind switch
        {
            RotationLawKind.Constant => ConstantLaw.Instance,
            RotationLawKind.FixedReference => new FixedReferenceLaw(
                fact.AllPassOrder,
                fact.Q,
                fact.FixedReferenceHz
                    ?? throw new ArgumentOutOfRangeException(
                        nameof(fact), "A lei de rotação com referência fixa precisa da frequência de referência.")),
            _ => new AllPassAtReferenceLaw(fact.AllPassOrder, fact.Q)
        };
    }
}

/// <summary>
/// The corner that makes an all-pass deliver an angle at a frequency. A second-order RBJ all-pass's lag runs from 360° at
/// a corner far below the reference to 0° far above it, monotonically for every positive Q, so a bisection on the
/// logarithmic corner finds the one angle asked for; the result is clamped below Nyquist like
/// <see cref="AllPassFilter"/> itself does.
/// </summary>
public static class RotationMath
{
    /// <summary>Lag of <paramref name="spec"/> at <paramref name="referenceHz"/>, unfolded into [0°, 180°] for the first
    /// order and [0°, 360°] for the second.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="spec"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The rate is not positive.</exception>
    public static double LagDegrees(AllPassSpec spec, double referenceHz, int processorSampleRateHz)
    {
        ArgumentNullException.ThrowIfNull(spec);
        if (processorSampleRateHz <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(processorSampleRateHz), processorSampleRateHz, "The processor sample rate must be positive.");
        }

        Complex response = AllPassFilter.Response(spec, referenceHz, processorSampleRateHz);
        double lag = -response.Phase * 180.0 / Math.PI;
        int range = spec.Type == AllPassType.FirstOrder ? 180 : 360;
        while (lag < 0.0)
        {
            lag += 360.0;
        }

        return lag > range ? range : lag;
    }

    /// <summary>The corner of an all-pass of <paramref name="order"/> and <paramref name="q"/> that delivers
    /// <paramref name="degrees"/> of lag at <paramref name="referenceHz"/>; NaN when the order cannot reach that angle.</summary>
    public static double SolveCornerHz(
        int order, double q, double degrees, double referenceHz, int processorSampleRateHz)
    {
        AllPassType type = order == 1 ? AllPassType.FirstOrder : AllPassType.SecondOrder;
        double maximum = order == 1 ? 180.0 : 360.0;
        if (!(degrees > 0.0) || degrees >= maximum)
        {
            // An angle at or past the family's own limit has no corner: the first order never reaches 180° before Nyquist.
            return double.NaN;
        }

        double ceiling = Math.Min(referenceHz * 64.0, processorSampleRateHz * 0.45);
        double low = Math.Max(referenceHz / 4096.0, 1e-3);
        if (LagDegrees(new AllPassSpec(type, low, q), referenceHz, processorSampleRateHz) < degrees)
        {
            return double.NaN;
        }

        for (int i = 0; i < 200 && LagDegrees(new AllPassSpec(type, ceiling, q), referenceHz, processorSampleRateHz) > degrees; i++)
        {
            ceiling *= 2.0;
            if (ceiling > processorSampleRateHz * 0.45)
            {
                return double.NaN;
            }
        }

        double high = ceiling;
        for (int i = 0; i < 80; i++)
        {
            double middle = Math.Sqrt(low * high);
            if (LagDegrees(new AllPassSpec(type, middle, q), referenceHz, processorSampleRateHz) >= degrees)
            {
                low = middle;
            }
            else
            {
                high = middle;
            }
        }

        return Math.Sqrt(low * high);
    }
}
