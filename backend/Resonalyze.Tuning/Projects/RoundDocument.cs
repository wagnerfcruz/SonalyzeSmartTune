namespace Resonalyze.Tuning.Projects;

/// <summary>A measurement round (Rodada): the captures taken under one configuration version, at one sample rate, in one
/// measurement session. Only captures of the same round may be summed (Req. 10.10).</summary>
/// <param name="Id">Unique within the project.</param>
/// <param name="ConfigVersionId">The configuration version active on the DSP during the round; the engine removes its
/// declared filters from the round's captures (Req. 11.4, 11.6).</param>
/// <param name="SampleRateHz">The sample rate of every capture of the round (Req. 9.5).</param>
/// <param name="Source">Where the round's captures come from.</param>
/// <param name="CreatedUtc">When the round started, in UTC.</param>
public sealed record RoundDocument(
    string Id,
    string ConfigVersionId,
    int SampleRateHz,
    CaptureSource Source,
    DateTimeOffset CreatedUtc);
