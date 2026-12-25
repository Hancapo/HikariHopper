namespace HikariHopper.Core;

/// <summary>
/// How a game's archives are written, when HikariHopper can write them (<see cref="ArchiveFormat.Writing"/>,
/// <see cref="ArchiveNode.Writing"/>): an edit to one archive in a root archive on disk, which saves the root in place,
/// and the new archives the explorer makes.
/// </summary>
public abstract class ArchiveWriting
{
    /// <summary>
    /// Applies <paramref name="edit"/> to the archive at <paramref name="archivePrefix"/> (its full path from the root
    /// archive; empty for the root) in the root archive at <paramref name="rootPath"/>, then saves the root in place.
    /// </summary>
    /// <param name="keys">The keys to write it with, when they're the format's; else it finds its own.</param>
    public abstract void Edit(string rootPath, ArchiveKeys? keys, string archivePrefix, Action<ArchiveEdit> edit);

    /// <summary>
    /// Replaces the file at <paramref name="entryPath"/> (its full path from the root archive, through nested archives)
    /// with standalone bytes, then saves the root in place.
    /// </summary>
    public abstract void Replace(string rootPath, ArchiveKeys? keys, string entryPath, byte[] data);

    /// <summary>A new archive named <paramref name="name"/>, with nothing in it.</summary>
    public abstract NewArchive Create(string name);

    /// <summary>A new archive named <paramref name="name"/>, holding what the folder <paramref name="folder"/> holds.</summary>
    public abstract NewArchive FromFolder(string name, string folder);

    /// <summary>A new archive named <paramref name="name"/>, holding what the zip in <paramref name="zip"/> holds.</summary>
    public abstract NewArchive FromZip(string name, Stream zip);

    /// <summary>
    /// Puts the archive just written at <paramref name="staging"/> in the place of the one at <paramref name="path"/>,
    /// which the game's world lets go of first (<see cref="GameWorld.LetGo"/>).
    /// </summary>
    protected static void PutInPlace(string staging, string path)
    {
        using (GameWorld.LetGo(path))
        {
            try
            {
                File.Move(staging, path, overwrite: true);
            }
            catch (UnauthorizedAccessException)
            {
                // Windows moves no file over one that's being read, though it was opened to be replaced (the folder tree
                // and the search index read archives in the background), but swaps the two.
                string old = staging + ".old";
                File.Replace(staging, path, old, ignoreMetadataErrors: true);
                File.Delete(old);
            }
        }
    }
}

/// <summary>A new archive, not yet anywhere: saved as a file, or written to bytes to go inside another archive.</summary>
public abstract class NewArchive
{
    public abstract void Save(string path);

    public abstract byte[] Write();
}

/// <summary>What is at a path in an archive being edited.</summary>
public enum ArchiveEditItem
{
    None,
    File,
    Folder,
}

/// <summary>
/// An archive open for an edit (<see cref="ArchiveWriting.Edit"/>), whatever its format: its folders and files by
/// their paths within it, normalized, "." for its root folder.
/// </summary>
public abstract class ArchiveEdit
{
    /// <summary>The names in the folder at <paramref name="folder"/>; null when there's no folder there.</summary>
    public abstract IReadOnlyList<string>? Names(string folder);

    /// <summary>Whether the folder at <paramref name="folder"/> holds a folder named <paramref name="name"/>, in any case.</summary>
    public abstract bool HoldsFolder(string folder, string name);

    /// <summary>What is at <paramref name="path"/>.</summary>
    public abstract ArchiveEditItem Find(string path);

    /// <summary>Adds a folder at <paramref name="path"/>; one already there stays as it is.</summary>
    public abstract void AddFolder(string path);

    /// <summary>Adds the file on disk at <paramref name="source"/> at <paramref name="path"/>, read as the archive is written.</summary>
    public abstract void AddFile(string path, string source);

    /// <summary>Adds standalone bytes at <paramref name="path"/>: a resource if they're one, else a plain file.</summary>
    public abstract void Add(string path, byte[] data);

    /// <summary>Removes the file or folder at <paramref name="path"/>, which can't be the root.</summary>
    public abstract void Remove(string path);

    /// <summary>Renames the entry named <paramref name="name"/> (exactly) in the folder at <paramref name="folder"/>.</summary>
    public abstract void Rename(string folder, string name, string newName);
}
