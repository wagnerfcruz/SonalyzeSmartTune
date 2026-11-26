using System.Collections.Immutable;
using Resonalyze.Dsp;

namespace Resonalyze.Tuning.Profiles;

/// <summary>
/// A car's layer over a catalog preset: the facts the user stated (<see cref="FactStatus.UserProvided"/>) or the electrical
/// fingerprint verified (<see cref="FactStatus.Verified"/>, with its <see cref="FitError"/>), keyed by
/// <see cref="DeviceFactKeys"/>, each value checked and in the fact's type. An unverified fact is not an override: the
/// catalog answers for it, so catalog corrections reach old projects.
/// </summary>
public sealed class ProfileOverrides
{
    private readonly ImmutableSortedDictionary<string, DeviceFact<object>> facts;

    private ProfileOverrides(ImmutableSortedDictionary<string, DeviceFact<object>> facts) => this.facts = facts;

    public static ProfileOverrides Empty { get; } =
        new(ImmutableSortedDictionary.Create<string, DeviceFact<object>>(StringComparer.Ordinal));

    /// <summary>The overridden facts in ordinal key order.</summary>
    public IReadOnlyDictionary<string, DeviceFact<object>> Facts => facts;

    /// <summary>Overrides rebuilt from stored facts, such as a project's or a request's; values may be JSON. Unverified
    /// entries are skipped and a user-provided entry drops any fit error.</summary>
    /// <exception cref="ArgumentException">An unknown key, an invalid value or a verified fact without its fit error, with
    /// the reason in Portuguese.</exception>
    public static ProfileOverrides From(IEnumerable<KeyValuePair<string, DeviceFact<object?>>> facts)
    {
        ArgumentNullException.ThrowIfNull(facts);

        ProfileOverrides overrides = Empty;
        foreach ((string factKey, DeviceFact<object?>? fact) in facts)
        {
            if (fact is null)
            {
                throw new ArgumentException(DeviceFactValues.Normalize(factKey, value: null).Message);
            }
            if (fact.Status == FactStatus.Unverified)
            {
                continue;
            }

            FitError? error = fact.Status == FactStatus.Verified ? fact.Error : null;
            overrides = overrides.With(factKey, fact.Value, fact.Status, error);
        }

        return overrides;
    }

    /// <summary>This layer with <paramref name="factKey"/> set to <paramref name="value"/>, as stated by the user or verified
    /// by the fingerprint; a verified value carries the error of its fit.</summary>
    /// <exception cref="ArgumentException">An unknown key, an invalid value or a verified value without a valid fit error,
    /// with the reason in Portuguese; or a status that is not an override's.</exception>
    public ProfileOverrides With(string factKey, object? value, FactStatus status, FitError? error = null)
    {
        ArgumentNullException.ThrowIfNull(factKey);
        if (status is not (FactStatus.UserProvided or FactStatus.Verified))
        {
            throw new ArgumentOutOfRangeException(
                nameof(status), status, "Only user-provided and verified facts override the catalog.");
        }
        if (status == FactStatus.UserProvided && error is not null)
        {
            throw new ArgumentException("A user-provided fact carries no fit error.", nameof(error));
        }

        GridResult<object?> normalized = DeviceFactValues.Normalize(factKey, value);
        if (!normalized.IsAccepted)
        {
            throw new ArgumentException(normalized.Message);
        }
        if (status == FactStatus.Verified && !IsValid(error))
        {
            throw new ArgumentException(
                $"Para marcar {DeviceFactKeys.Label(factKey)} como verificado, informe o erro do modelo com valores " +
                "válidos e não negativos.");
        }

        var fact = new DeviceFact<object>(normalized.Value!, status, error);
        return new ProfileOverrides(facts.SetItem(factKey, fact));
    }

    private static bool IsValid(FitError? error) =>
        error is not null &&
        IsNonNegative(error.MagnitudeRmsDb) &&
        IsNonNegative(error.MagnitudeMaxDb) &&
        IsNonNegative(error.PhaseRmsDeg) &&
        IsNonNegative(error.PhaseMaxDeg);

    private static bool IsNonNegative(double value) => double.IsFinite(value) && value >= 0;
}
