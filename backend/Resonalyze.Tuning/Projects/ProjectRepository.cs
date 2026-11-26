using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Resonalyze.Tuning.Projects;

/// <summary>
/// Keeps each car's project as one file, <c>&lt;id&gt;.sstproj.json</c>, directly inside a projects directory
/// (Armazenamento_de_Projeto, Req. 4).
/// <list type="bullet">
/// <item><description>Ids are lowercase ASCII letters and digits in groups joined by single hyphens, 1 to 64 characters
/// (Req. 4.9). Any other id is refused before a path is built, and every path is checked to sit directly inside
/// <see cref="RootDirectory"/>, so no file is read or written elsewhere.</description></item>
/// <item><description><see cref="Save"/> writes <c>&lt;id&gt;.sstproj.json.tmp</c> in the same directory, flushes it to
/// the storage device and only then puts it in place of the project file with one rename. A failure at any step leaves
/// the previous file as it was, and the temporary file is deleted (Req. 4.10). A document that a load would refuse is not
/// written, so a saved project opens again.</description></item>
/// <item><description><see cref="Load"/> refuses, with the reason in Portuguese, an invalid id, a missing or unreadable
/// file, a file <see cref="ProjectSerializer"/> refuses, a file whose <c>projectId</c> is not its name, and content that
/// does not hold together, such as configuration versions out of sequence or a capture of a round the project does not
/// have (Req. 4.8). Loading changes nothing, so a refusal leaves the caller's session as it was.</description></item>
/// </list>
/// The repository stores documents as given: callers stamp <see cref="ProjectDocument.UpdatedUtc"/> and append versions
/// with <see cref="ConfigVersionLog"/>. Saves, loads and listings of one instance run one at a time. Nothing touches the
/// disk before the first call, and the directory is created on the first save.
/// </summary>
public sealed partial class ProjectRepository
{
    /// <summary>The extension of a project file, as in <c>civic-steg.sstproj.json</c>.</summary>
    public const string FileExtension = ".sstproj.json";

    /// <summary>The extension of the file a save writes before it takes the place of the project file.</summary>
    public const string TemporaryFileExtension = FileExtension + ".tmp";

    /// <summary>The longest project id, in characters.</summary>
    public const int MaxIdLength = 64;

    /// <summary>Code of an id that is not a valid project id.</summary>
    public const string InvalidIdCode = "INVALID_ID";

    /// <summary>Code of an id with no project file.</summary>
    public const string NotFoundCode = "PROJECT_NOT_FOUND";

    /// <summary>Code of a project file the file system refused to read.</summary>
    public const string ReadFailedCode = "PROJECT_READ_FAILED";

    /// <summary>Code of a document not saved because a load would refuse it.</summary>
    public const string InvalidContentCode = "PROJECT_INVALID";

    /// <summary>Code of a save the file system refused.</summary>
    public const string WriteFailedCode = "PROJECT_WRITE_FAILED";

    private const string InvalidIdMessage =
        "O identificador do projeto é inválido: use de 1 a 64 caracteres, só letras minúsculas sem acento, dígitos e " +
        "hífens, sem hífen no início, no fim ou repetido (por exemplo, civic-steg).";

    private readonly IProjectFileSystem fileSystem;
    private readonly SemaphoreSlim gate = new(1, 1);

    /// <param name="rootDirectory">The projects directory; a relative path is taken from the current directory. It need
    /// not exist yet.</param>
    /// <param name="fileSystem">The file operations; the disk when null.</param>
    public ProjectRepository(string rootDirectory, IProjectFileSystem? fileSystem = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        RootDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootDirectory));
        this.fileSystem = fileSystem ?? PhysicalProjectFileSystem.Instance;
    }

    /// <summary>The full path of the projects directory, without a trailing separator.</summary>
    public string RootDirectory { get; }

    /// <summary><c>~/Documents/SonalyzeSmartTune/Projetos</c>: the projects directory when none is configured.</summary>
    public static string DefaultRootDirectory => Path.Combine(HomeDirectory, "Documents", "SonalyzeSmartTune", "Projetos");

    /// <summary>The projects directory for a configured value such as <c>Projects:Root</c>:
    /// <see cref="DefaultRootDirectory"/> when the value is null or blank, otherwise the value as a full path, with a
    /// leading <c>~</c> or <c>~/</c> standing for the user's home directory.</summary>
    public static string ResolveRootDirectory(string? configuredRoot)
    {
        if (string.IsNullOrWhiteSpace(configuredRoot))
        {
            return DefaultRootDirectory;
        }

        string root = configuredRoot.Trim();
        if (root == "~")
        {
            root = HomeDirectory;
        }
        else if (root.Length > 1 && root[0] == '~' &&
                 (root[1] == Path.DirectorySeparatorChar || root[1] == Path.AltDirectorySeparatorChar))
        {
            root = Path.Join(HomeDirectory, root[2..]);
        }

        return Path.GetFullPath(root);
    }

    /// <summary>True when <paramref name="projectId"/> has 1 to 64 characters and matches
    /// <c>^[a-z0-9]+(-[a-z0-9]+)*$</c> (Req. 4.9).</summary>
    public static bool IsValidId([NotNullWhen(true)] string? projectId) =>
        projectId is { Length: > 0 and <= MaxIdLength } && IdPattern().IsMatch(projectId);

    /// <summary>Writes <paramref name="project"/> to the file named after its id, replacing the previous save.</summary>
    /// <returns><see cref="ProjectSaveStatus.Saved"/>, or the reason nothing changed: an invalid id, content a load would
    /// refuse, or a write the file system refused, in which case the previous file is intact.</returns>
    public ProjectSaveResult Save(ProjectDocument project)
    {
        ArgumentNullException.ThrowIfNull(project);

        string projectId = project.ProjectId;
        if (!IsValidId(projectId))
        {
            return new ProjectSaveResult(ProjectSaveStatus.InvalidId, InvalidIdCode, InvalidIdMessage);
        }

        string? problem = FindContentProblem(project);
        if (problem is not null)
        {
            return new ProjectSaveResult(
                ProjectSaveStatus.InvalidContent, InvalidContentCode, $"O projeto não pode ser gravado: {problem}.");
        }

        string json = ProjectSerializer.Serialize(project);
        string path = PathInRoot(projectId + FileExtension);
        string temporaryPath = PathInRoot(projectId + TemporaryFileExtension);

        gate.Wait();
        try
        {
            fileSystem.CreateDirectory(RootDirectory);
            fileSystem.WriteAllTextDurably(temporaryPath, json);
            fileSystem.Move(temporaryPath, path);
            return new ProjectSaveResult(ProjectSaveStatus.Saved);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new ProjectSaveResult(
                ProjectSaveStatus.WriteFailed,
                WriteFailedCode,
                $"Não foi possível gravar o projeto '{projectId}'. A versão anterior do arquivo, se havia uma, continua " +
                "intacta.");
        }
        finally
        {
            // After the rename there is nothing left to delete; after a failure this removes a partial file.
            TryDelete(temporaryPath);
            gate.Release();
        }
    }

    /// <summary>The project saved under <paramref name="projectId"/>, or the reason it cannot be opened.</summary>
    public ProjectLoadResult Load(string projectId)
    {
        if (!IsValidId(projectId))
        {
            return new ProjectLoadResult(ProjectLoadStatus.InvalidId, Project: null, InvalidIdCode, InvalidIdMessage);
        }

        string path = PathInRoot(projectId + FileExtension);
        string json;
        gate.Wait();
        try
        {
            json = fileSystem.ReadAllText(path);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return new ProjectLoadResult(
                ProjectLoadStatus.NotFound,
                Project: null,
                NotFoundCode,
                $"O projeto '{projectId}' não foi encontrado na pasta de projetos.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new ProjectLoadResult(
                ProjectLoadStatus.ReadFailed,
                Project: null,
                ReadFailedCode,
                $"Não foi possível ler o arquivo do projeto '{projectId}'. Verifique se ele está acessível e tente de novo.");
        }
        finally
        {
            gate.Release();
        }

        ProjectLoadResult result = ProjectSerializer.Deserialize(json);
        if (!result.IsLoaded)
        {
            return result;
        }

        // A renamed or copied file would otherwise open under one id and save under another.
        string? problem = string.Equals(result.Project.ProjectId, projectId, StringComparison.Ordinal)
            ? ProjectIntegrity.FindProblem(result.Project)
            : $"o identificador gravado no arquivo (projectId) não corresponde ao nome do arquivo, {projectId}{FileExtension}";
        return problem is null ? result : ProjectSerializer.Corrupt(problem);
    }

    /// <summary>The projects in the directory, by id in ordinal order: every file named <c>&lt;id&gt;.sstproj.json</c>
    /// with a valid id. A listed project may still fail to load; <see cref="Load"/> says why.</summary>
    /// <exception cref="IOException">The file system refused to list the directory.</exception>
    /// <exception cref="UnauthorizedAccessException">The file system refused to list the directory.</exception>
    public IReadOnlyList<ProjectListing> List()
    {
        IReadOnlyList<ProjectFileEntry> files;
        gate.Wait();
        try
        {
            files = fileSystem.EnumerateFiles(RootDirectory, "*" + FileExtension);
        }
        finally
        {
            gate.Release();
        }

        var listings = new List<ProjectListing>(files.Count);
        foreach (ProjectFileEntry file in files)
        {
            string name = Path.GetFileName(file.Path);
            if (!name.EndsWith(FileExtension, StringComparison.Ordinal))
            {
                continue;
            }

            string projectId = name[..^FileExtension.Length];
            if (IsValidId(projectId))
            {
                listings.Add(new ProjectListing(projectId, file.LastWriteUtc));
            }
        }

        listings.Sort((a, b) => string.CompareOrdinal(a.ProjectId, b.ProjectId));
        return listings;
    }

    private static string HomeDirectory => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    // What a load would refuse beyond the id, which the caller checked: the serializer's rules, then the content's.
    private static string? FindContentProblem(ProjectDocument project) =>
        project.FormatVersion != ProjectDocument.CurrentFormatVersion
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"a versão de formato {project.FormatVersion} não é a versão {ProjectDocument.CurrentFormatVersion}, " +
                $"que este SmartTune grava")
            : ProjectDocumentValidator.FindProblem(project) ?? ProjectIntegrity.FindProblem(project);

    // A name built from a valid id cannot leave the root; the check keeps it so whatever the id rules become.
    private string PathInRoot(string fileName)
    {
        string path = Path.GetFullPath(Path.Join(RootDirectory, fileName));
        if (!string.Equals(Path.GetDirectoryName(path), RootDirectory, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"The file '{fileName}' would fall outside the projects directory.");
        }

        return path;
    }

    // The save's result stands whether or not the clean-up succeeds.
    private void TryDelete(string path)
    {
        try
        {
            fileSystem.DeleteFile(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    // \z, not $: in .NET, $ also matches before a final newline.
    [GeneratedRegex(@"^[a-z0-9]+(?:-[a-z0-9]+)*\z")]
    private static partial Regex IdPattern();
}

/// <summary>A project in the projects directory.</summary>
/// <param name="ProjectId">The id, taken from the file name.</param>
/// <param name="LastWriteUtc">When the file was last written, by the file system's clock.</param>
public sealed record ProjectListing(string ProjectId, DateTimeOffset LastWriteUtc);
