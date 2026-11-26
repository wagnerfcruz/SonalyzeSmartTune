namespace Resonalyze.Dsp;

public enum RewImportProblem
{
    None,
    NoHeaders,
    Unreadable,
    WindowApplied,
    MinimumPhase,
    NoSampleInterval,
    FractionalRate,
    NoStartTime,
    Truncated,
    TimeZeroOutsideBuffer,
    NormalisedWithoutPeak,
    Empty
}

public readonly record struct RewImpulseParseResult(
    RewImpulseResponseTextFile? File,
    RewImportProblem Code,
    string? Problem);
