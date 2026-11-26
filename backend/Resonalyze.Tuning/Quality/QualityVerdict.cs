using System.Text.Json.Serialization;

namespace Resonalyze.Tuning.Quality;

/// <summary>The outcome of one quality check, or of a whole capture. Stored and exchanged as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CheckStatus>))]
public enum CheckStatus
{
    /// <summary>Aprovada.</summary>
    Passed = 0,

    /// <summary>Aprovada com aviso.</summary>
    Warning = 1,

    /// <summary>Reprovada: no decision of the engine rests on the capture.</summary>
    Failed = 2,

    /// <summary>Não avaliada: the capture lacks what the check reads, such as the coherence of a REW import (Req. 10.7).
    /// It never fails a capture.</summary>
    NotEvaluated = 3
}

/// <summary>One check of the quality gate (Req. 10.1).</summary>
/// <param name="Code">Stable English code for tests and the CLI.</param>
/// <param name="Status">The outcome of the check.</param>
/// <param name="Message">The reason, in Portuguese.</param>
/// <param name="Value">What the check measured, in the check's unit; null when nothing was measured.</param>
/// <param name="Limit">The threshold the value was held against; null when the check has none.</param>
public sealed record QualityCheck(string Code, CheckStatus Status, string Message, double? Value, double? Limit)
{
    /// <summary>True when the check only reports, such as the absolute polarity of Req. 10.12: it is shown with the
    /// verdict but never decides it, so an informational <see cref="CheckStatus.Passed"/> cannot turn a capture nobody
    /// evaluated into an approved one.</summary>
    public bool Informational { get; init; }
}

/// <summary>The quality gate's verdict on a capture.</summary>
/// <param name="Overall">The worst outcome among the threshold checks of <paramref name="Checks"/>, not counting the
/// checks not evaluated and never counting an <see cref="QualityCheck.Informational"/> one.</param>
/// <param name="Checks">Every check run on the capture, informational ones included.</param>
public sealed record QualityVerdict(CheckStatus Overall, IReadOnlyList<QualityCheck> Checks);
