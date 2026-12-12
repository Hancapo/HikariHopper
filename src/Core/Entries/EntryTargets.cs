namespace HikariHopper.Core;

/// <summary>Summary of the open workspace for the title and status bar.</summary>
public sealed record WorkspaceInfo(string Name, string SourcePath, string Version, string Platform);

/// <summary>A game installation whose keys have been loaded: its folder, its edition (<see cref="GameCatalog"/>) and its keys.</summary>
/// <remarks>What it is as one game in particular is that game's (GTA V's: LoadedGta5).</remarks>
public sealed record LoadedGame(string Root, string Edition, ArchiveKeys Keys)
{
    /// <summary>Its game's module; null for an edition no game has.</summary>
    public GameModule? Module => GameCatalog.Edition(Edition)?.Game.Module;
}

/// <summary>An archived file that can be saved back into its root RPF, by the archive's format (<see cref="ArchiveNode.Writing"/>).</summary>
public sealed record ArchiveEntryTarget(string RootPath, string EntryPath, ArchiveKeys? Keys, ArchiveNode SourceArchive)
{
    /// <summary>Releases source handles before Windows atomically replaces the RPF.</summary>
    public void Prepare() => SourceArchive.Close();

    /// <summary>Replaces one entry and atomically saves its root RPF archive.</summary>
    public void Save(byte[] data)
    {
        ArchiveWriting writing = SourceArchive.Root.Writing ?? throw new ArgumentException(SourceArchive.Root.ReadOnlyReason);
        Prepare();
        writing.Replace(RootPath, Keys, EntryPath, data);
    }
}

/// <summary>
/// Where a new entry is created: a loose folder or a directory inside an (optionally nested) RPF, which is written with
/// <paramref name="Keys"/> when they're its format's. <paramref name="Writing"/> makes the new archives created in a
/// loose folder: the open game's format, else <see cref="ArchiveWriting.Default"/>. <paramref name="Game"/>, the game
/// open there, makes its new texture dictionaries.
/// </summary>
public sealed record EntryCreationTarget(
    string? Directory = null,
    string? ArchivePath = null,
    string ArchivePrefix = "",
    string InternalDirectory = ".",
    LoadedGame? Game = null,
    ArchiveKeys? Keys = null,
    ArchiveWriting? Writing = null)
{
    public bool InArchive => ArchivePath is not null;
}

/// <summary>Items selected for deletion at one location.</summary>
public sealed record EntryDeletionTarget(
    EntryCreationTarget Location,
    IReadOnlyList<string> LoosePaths,
    IReadOnlyList<string> ArchivePaths)
{
    public bool InArchive => Location.InArchive;
}
