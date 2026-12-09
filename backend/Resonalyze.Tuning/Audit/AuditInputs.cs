using Resonalyze.Tuning.Sheets;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Audit;

/// <summary>
/// What the auditor reads (Req. 24.1): a project with its rounds and captures, and the current DSP configuration as a
/// Folha_STEG. The round defaults to the project's latest; the sheet must cover every channel of the car, so an
/// incomplete configuration is refused instead of audited halfway (Req. 24.4).
/// </summary>
/// <param name="Project">The project as its file stores it.</param>
/// <param name="Config">The current DSP configuration, read from a sheet in JSON or CSV.</param>
/// <param name="RoundId">The round to audit; null reads the project's latest.</param>
public sealed record AuditInputs(ProjectDocument Project, DspSheet Config, string? RoundId = null);