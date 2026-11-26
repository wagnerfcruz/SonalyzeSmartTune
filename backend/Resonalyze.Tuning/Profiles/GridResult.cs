namespace Resonalyze.Tuning.Profiles;

public enum GridStatus
{
    /// <summary>The device takes the value as given or snapped onto its grid.</summary>
    Accepted,

    /// <summary>The value is a kind the device has but beyond its reach, such as a delay above the ceiling;
    /// <see cref="GridResult{T}.ExcessMs"/> says by how much.</summary>
    Infeasible,

    /// <summary>The device does not offer the value at all, such as a filter slope off its list.</summary>
    Rejected
}

/// <summary>A value checked against a device. <see cref="Value"/> is the value on the grid when accepted and the value as
/// given otherwise. <see cref="Code"/> is stable English for tests and the CLI; <see cref="Message"/> is the reason in
/// Portuguese.</summary>
public sealed record GridResult<T>(
    GridStatus Status,
    T Value,
    string? Code = null,
    string? Message = null,
    double? ExcessMs = null)
{
    public bool IsAccepted => Status == GridStatus.Accepted;
}

internal static class GridResult
{
    public static GridResult<T> Accepted<T>(T value) => new(GridStatus.Accepted, value);

    public static GridResult<T> Infeasible<T>(T value, string code, string message, double excessMs) =>
        new(GridStatus.Infeasible, value, code, message, excessMs);

    public static GridResult<T> Rejected<T>(T value, string code, string message) =>
        new(GridStatus.Rejected, value, code, message);
}
