namespace Resonalyze.Tuning.Envelope;

/// <summary>
/// How far a limit is trusted (T20). <see cref="Measured"/> is a limit a supervised test observed on this car,
/// <see cref="Nominal"/> is one a datasheet or the catalog states, and <see cref="Unknown"/> is one nobody stated. The
/// numeric order is the trust's, so combining limits can only lower it: a nominal or unknown limit is never promoted to
/// measured.
/// </summary>
public enum LimitOrigin
{
    /// <summary>Nobody stated the limit.</summary>
    Unknown = 0,

    /// <summary>A datasheet or the catalog states the limit; it was not observed on this car.</summary>
    Nominal = 1,

    /// <summary>A supervised test observed the limit on this car.</summary>
    Measured = 2
}

/// <summary>The rules that keep <see cref="LimitOrigin"/> honest: a limit is measured only when a test observed it, and
/// combining limits takes the weakest origin.</summary>
public static class LimitOriginRules
{
    /// <summary>The origin of a limit a supervised test read: <see cref="LimitOrigin.Measured"/> when the test observed it,
    /// <see cref="LimitOrigin.Unknown"/> otherwise. A test that did not observe the limit certifies nothing.</summary>
    public static LimitOrigin FromMeasurement(bool observed) =>
        observed ? LimitOrigin.Measured : LimitOrigin.Unknown;

    /// <summary>The origin of a limit a datasheet or the catalog states: <see cref="LimitOrigin.Nominal"/> when it is
    /// stated, <see cref="LimitOrigin.Unknown"/> otherwise.</summary>
    public static LimitOrigin FromSpecification(bool stated) =>
        stated ? LimitOrigin.Nominal : LimitOrigin.Unknown;

    /// <summary>The weaker of two origins: combining limits can only lower the trust.</summary>
    public static LimitOrigin Weakest(LimitOrigin left, LimitOrigin right) =>
        (int)left <= (int)right ? left : right;

    /// <summary>The weakest origin of <paramref name="origins"/>; <see cref="LimitOrigin.Unknown"/> when the list is
    /// empty, because a limit nobody stated is not trusted.</summary>
    public static LimitOrigin Weakest(IReadOnlyList<LimitOrigin> origins)
    {
        ArgumentNullException.ThrowIfNull(origins);

        LimitOrigin weakest = LimitOrigin.Measured;
        for (int i = 0; i < origins.Count; i++)
        {
            weakest = Weakest(weakest, origins[i]);
        }

        return origins.Count == 0 ? LimitOrigin.Unknown : weakest;
    }
}

/// <summary>
/// One limit of a stage: its value and how far it is trusted. A limit with no value is
/// <see cref="LimitOrigin.Unknown"/> whatever origin the caller passed, so a missing number can never be read as a
/// measured one.
/// </summary>
/// <param name="Value">The limit in its own unit; null when nobody stated it.</param>
/// <param name="Origin">How far the value is trusted.</param>
public readonly record struct StageLimit(double? Value, LimitOrigin Origin)
{
    /// <summary>A limit nobody stated.</summary>
    public static StageLimit Unknown { get; } = new(null, LimitOrigin.Unknown);

    /// <summary>A limit a supervised test observed; a test that did not read it leaves the limit unknown.</summary>
    public static StageLimit Measured(double? value) => Of(value, LimitOrigin.Measured);

    /// <summary>A limit a datasheet or the catalog states; a limit nobody stated is unknown.</summary>
    public static StageLimit Nominal(double? value) => Of(value, LimitOrigin.Nominal);

    /// <summary><paramref name="value"/> with <paramref name="origin"/>, or <see cref="Unknown"/> when the value is
    /// null: a limit without a number is not trusted at all.</summary>
    public static StageLimit Of(double? value, LimitOrigin origin) =>
        value is null ? Unknown : new(value, origin);

    /// <summary>True when a number was stated.</summary>
    public bool IsKnown => Value is not null;

    /// <summary>The value when a supervised test observed it; null otherwise, so a nominal limit never passes for a
    /// measured one.</summary>
    public double? MeasuredValue => Origin == LimitOrigin.Measured ? Value : null;
}
