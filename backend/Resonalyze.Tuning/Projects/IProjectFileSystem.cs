namespace Resonalyze.Tuning.Projects;

/// <summary>
/// The file operations of <see cref="ProjectRepository"/>, so a test can stand in for the disk: fail at any step of a
/// save to check that the previous file survives (Req. 4.10), or record every path the repository touches to check that
/// it stays inside the projects directory (Req. 4.9). <see cref="PhysicalProjectFileSystem"/> is the disk.
/// <para>Failures surface as <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/>, as <see cref="File"/>
/// reports them; the repository turns them into results.</para>
/// </summary>
public interface IProjectFileSystem
{
    /// <summary>Creates the directory at <paramref name="path"/> and any missing parents; nothing when it exists.</summary>
    void CreateDirectory(string path);

    /// <summary>Writes <paramref name="contents"/> as UTF-8 to the file at <paramref name="path"/>, replacing any file
    /// there, and returns only once the bytes have been flushed to the storage device.</summary>
    void WriteAllTextDurably(string path, string contents);

    /// <summary>Renames <paramref name="sourcePath"/> to <paramref name="destinationPath"/> in one step, replacing the
    /// file at the destination when there is one.</summary>
    void Move(string sourcePath, string destinationPath);

    /// <summary>Deletes the file at <paramref name="path"/>; nothing when there is none.</summary>
    void DeleteFile(string path);

    /// <summary>The text of the file at <paramref name="path"/>.</summary>
    /// <exception cref="FileNotFoundException">There is no such file.</exception>
    /// <exception cref="DirectoryNotFoundException">There is no such directory.</exception>
    string ReadAllText(string path);

    /// <summary>The files directly inside <paramref name="directory"/> whose names match <paramref name="searchPattern"/>,
    /// in which <c>*</c> stands for any run of characters; none when the directory does not exist.</summary>
    IReadOnlyList<ProjectFileEntry> EnumerateFiles(string directory, string searchPattern);
}

/// <summary>A file found by <see cref="IProjectFileSystem.EnumerateFiles"/>.</summary>
/// <param name="Path">The full path of the file.</param>
/// <param name="LastWriteUtc">When the file was last written, by the file system's clock.</param>
public readonly record struct ProjectFileEntry(string Path, DateTimeOffset LastWriteUtc);
