using System.Diagnostics.CodeAnalysis;

namespace Resonalyze.Tuning.Projects;

/// <summary>What became of reading a project file.</summary>
public enum ProjectLoadStatus
{
    /// <summary>The file was read into <see cref="ProjectLoadResult.Project"/>.</summary>
    Loaded,

    /// <summary>The file is not valid JSON, is not a SmartTune project, or lacks or garbles a value every project carries
    /// (Req. 4.8).</summary>
    Corrupt,

    /// <summary>The file declares a format version this SmartTune does not read (Req. 4.8).</summary>
    UnknownFormatVersion,

    /// <summary>The requested id is not a valid project id (Req. 4.8, 4.9), so no file was read.</summary>
    InvalidId,

    /// <summary>The projects directory holds no project with the requested id.</summary>
    NotFound,

    /// <summary>The project file exists but the file system refused to read it, for example for lack of
    /// permission.</summary>
    ReadFailed
}

/// <summary>The outcome of reading a project file. A refused file yields no project at all, so nothing half-read reaches
/// the measurement session (Req. 4.8).</summary>
/// <param name="Status">Whether the file was read and, if not, why.</param>
/// <param name="Project">The project read; null unless <paramref name="Status"/> is
/// <see cref="ProjectLoadStatus.Loaded"/>.</param>
/// <param name="Code">Stable English code of a refusal, for tests, the API and the CLI, such as
/// <see cref="ProjectSerializer.CorruptCode"/> or <see cref="ProjectRepository.NotFoundCode"/>; null for a loaded
/// file.</param>
/// <param name="Message">The reason for a refusal, in Portuguese; null for a loaded file.</param>
public sealed record ProjectLoadResult(
    ProjectLoadStatus Status,
    ProjectDocument? Project,
    string? Code = null,
    string? Message = null)
{
    [MemberNotNullWhen(true, nameof(Project))]
    public bool IsLoaded => Status == ProjectLoadStatus.Loaded && Project is not null;
}
