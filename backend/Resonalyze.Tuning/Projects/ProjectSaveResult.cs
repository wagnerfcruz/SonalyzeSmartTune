namespace Resonalyze.Tuning.Projects;

/// <summary>What became of saving a project.</summary>
public enum ProjectSaveStatus
{
    /// <summary>The project file now holds the project.</summary>
    Saved,

    /// <summary>The project id is not lowercase letters and digits in groups joined by single hyphens, 1 to 64 characters
    /// (Req. 4.9); nothing was written.</summary>
    InvalidId,

    /// <summary>The document is one a load would refuse, such as a capture of a round the project does not have; nothing
    /// was written.</summary>
    InvalidContent,

    /// <summary>The file system refused the write. The project file, if there was one, still holds the previous save
    /// (Req. 4.10).</summary>
    WriteFailed
}

/// <summary>The outcome of saving a project.</summary>
/// <param name="Status">Whether the project was saved and, if not, why.</param>
/// <param name="Code">Stable English code of a refusal, for tests, the API and the CLI, such as
/// <see cref="ProjectRepository.WriteFailedCode"/>; null for a saved project.</param>
/// <param name="Message">The reason for a refusal, in Portuguese; null for a saved project.</param>
public sealed record ProjectSaveResult(ProjectSaveStatus Status, string? Code = null, string? Message = null)
{
    public bool IsSaved => Status == ProjectSaveStatus.Saved;
}
