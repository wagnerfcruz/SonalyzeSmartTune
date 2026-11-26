using System.Text;

namespace Resonalyze.Tuning.Projects;

/// <summary>The disk, through <see cref="File"/> and <see cref="Directory"/>: what <see cref="ProjectRepository"/> uses
/// unless it is given another <see cref="IProjectFileSystem"/>.</summary>
public sealed class PhysicalProjectFileSystem : IProjectFileSystem
{
    // A byte order mark is not part of the JSON text, so none is written.
    private static readonly UTF8Encoding Utf8WithoutBom = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly EnumerationOptions TopDirectoryOnly = new() { RecurseSubdirectories = false };

    private PhysicalProjectFileSystem()
    {
    }

    /// <summary>The one instance; it holds no state.</summary>
    public static PhysicalProjectFileSystem Instance { get; } = new();

    public void CreateDirectory(string path) => Directory.CreateDirectory(path);

    public void WriteAllTextDurably(string path, string contents)
    {
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        using (var writer = new StreamWriter(stream, Utf8WithoutBom, bufferSize: -1, leaveOpen: true))
        {
            writer.Write(contents);
        }

        stream.Flush(flushToDisk: true);
    }

    public void Move(string sourcePath, string destinationPath) =>
        File.Move(sourcePath, destinationPath, overwrite: true);

    public void DeleteFile(string path) => File.Delete(path);

    public string ReadAllText(string path) => File.ReadAllText(path);

    public IReadOnlyList<ProjectFileEntry> EnumerateFiles(string directory, string searchPattern)
    {
        var info = new DirectoryInfo(directory);
        if (!info.Exists)
        {
            return Array.Empty<ProjectFileEntry>();
        }

        return info.EnumerateFiles(searchPattern, TopDirectoryOnly)
            .Select(file => new ProjectFileEntry(file.FullName, new DateTimeOffset(file.LastWriteTimeUtc)))
            .ToArray();
    }
}
