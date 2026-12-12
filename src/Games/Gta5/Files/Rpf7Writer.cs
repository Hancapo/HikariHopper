using FiveFury.Cryptography;
using FiveFury.Rpf;
using HikariHopper.Core;

namespace HikariHopper.Games.Gta5.Files;

/// <summary>
/// GTA V's RPF7 archives, written through FiveFury (<see cref="Rpf7ArchiveNode"/>): each edit opens the root RPF
/// afresh, walks to the nested archive concerned, changes it, writes every edited nested archive back into its owner and
/// atomically replaces the root file.
/// </summary>
public sealed class Rpf7Writer : ArchiveWriting
{
    /// <summary>The one writer, the format's (<see cref="ArchiveFormat.Writing"/>).</summary>
    public static Rpf7Writer Instance { get; } = new();

    private Rpf7Writer()
    {
    }

    // GTA V's keys, else any installation's cached ones, as the archive is read with; an archive that isn't encrypted
    // needs none.
    private static GameCrypto? CryptoOf(ArchiveKeys? keys) => (keys as Rpf7Keys ?? Rpf7Keys.Default())?.Crypto;

    public override void Edit(string rootPath, ArchiveKeys? keys, string archivePrefix, Action<ArchiveEdit> edit) =>
        Mutate(rootPath, CryptoOf(keys), archivePrefix, archive => edit(new Rpf7Edit(archive)));

    public override void Replace(string rootPath, ArchiveKeys? keys, string entryPath, byte[] data) =>
        ReplaceEntry(rootPath, CryptoOf(keys), entryPath, data);

    public override NewArchive Create(string name) => new New(new RpfArchive(name));

    public override NewArchive FromFolder(string name, string folder) => new New(RpfArchive.FromDirectory(folder, name));

    public override NewArchive FromZip(string name, Stream zip) => new New(RpfArchive.FromZip(zip, name));

    private sealed class New(RpfArchive archive) : NewArchive
    {
        public override void Save(string path) => archive.Save(path);

        public override byte[] Write() => archive.Write();
    }

    /// <param name="rootPath">The root RPF on disk.</param>
    /// <param name="archivePrefix">Full path of the nested archive to edit; empty for the root.</param>
    public static void Mutate(string rootPath, GameCrypto? crypto, string archivePrefix, Action<RpfArchive> mutation) =>
        Edit(rootPath, crypto, keepsTables: false, root =>
        {
            ArchiveNode target = root.NestedAt(archivePrefix);
            mutation(((Rpf7ArchiveNode)target).Archive);
            return target;
        });

    /// <summary>Replaces the file at <paramref name="entryPath"/> (a full path from the root) with standalone bytes.</summary>
    public static void ReplaceEntry(string rootPath, GameCrypto? crypto, string entryPath, byte[] data) =>
        Edit(rootPath, crypto, GameTextures.KeepsTables(entryPath), root =>
        {
            var (node, entry) = root.FindEntry(entryPath)
                ?? throw new ArgumentException($"Could not find archive entry: {entryPath}");
            switch (Rpf7ArchiveNode.Native(entry))
            {
                case RpfResourceFileEntry resource:
                    resource.Replace(data);
                    break;
                case RpfBinaryFileEntry binary:
                    binary.Replace(data, binary.Compression);
                    break;
                default:
                    throw new ArgumentException($"Could not find archive entry: {entryPath}");
            }
            return node;
        });

    /// <summary>Adds a standalone file: RSC7 data becomes a resource entry, anything else a binary.</summary>
    public static void AddStandalone(RpfArchive archive, string path, byte[] data)
    {
        if (data.AsSpan().StartsWith("RSC7"u8))
            archive.AddResource(path, data);
        else
            archive.AddBinary(path, data);
    }

    // Each edit reads the root RPF afresh and replaces it whole, so two at once would lose the first one's change: an
    // explorer change, a texture save and a model save each wait for the one before to be written.
    private static readonly Lock EditGate = new();

    // With keepsTables, the edit only gives a texture dictionary or a model new contents, which leaves the game's texture
    // tables as they are; any other edit marks them as to be made again (GameTextures.Changed).
    private static void Edit(string rootPath, GameCrypto? crypto, bool keepsTables, Func<ArchiveNode, ArchiveNode> edit)
    {
        lock (EditGate)
            EditAlone(rootPath, crypto, keepsTables, edit);
    }

    private static void EditAlone(string rootPath, GameCrypto? crypto, bool keepsTables, Func<ArchiveNode, ArchiveNode> edit)
    {
        string path = Path.GetFullPath(rootPath);
        string staging = Path.Combine(Path.GetDirectoryName(path)!, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            Rpf7ArchiveNode root = Rpf7ArchiveNode.OpenRoot(path, crypto is null ? null : new Rpf7Keys(crypto));
            try
            {
                for (ArchiveNode? node = edit(root); node?.Parent is not null; node = node.Parent)
                {
                    var binary = (RpfBinaryFileEntry)Rpf7ArchiveNode.Native(node.Entry!);
                    binary.Replace(((Rpf7ArchiveNode)node).Archive.Write(crypto), binary.Compression);
                }
                using var output = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                // Measured against the archive as it was, and stopped mid-write if asked: the staging file goes, and
                // the archive is as it was.
                root.Archive.Write(OperationProgress.Current.Track(output, new FileInfo(path).Length, Path.GetFileName(path)), crypto);
                output.Flush(flushToDisk: true);
            }
            finally { root.Close(); }
            GameTextures.WaitForArchiveReaders(path);
            // The last moment to stop: after this the archive is the new one.
            OperationProgress.Current.Check();
            // Before the archive is replaced, so no save that ends meanwhile keeps the tables for it.
            if (!keepsTables)
                GameTextures.Changed(path);
            File.Move(staging, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(staging))
                File.Delete(staging);
        }
    }

    // An RPF7 archive as the explorer's entry operations change it, by paths within it.
    private sealed class Rpf7Edit(RpfArchive archive) : ArchiveEdit
    {
        private RpfDirectoryEntry? Folder(string path)
        {
            string normalized = EntryNames.NormalizedDirectory(path);
            return normalized == "." ? archive.Root : archive.Find(normalized) as RpfDirectoryEntry;
        }

        public override IReadOnlyList<string>? Names(string folder) => Folder(folder)?.Children.Select(child => child.Name).ToList();

        public override bool HoldsFolder(string folder, string name) => Folder(folder) is { } directory
            && directory.Children.Any(child => child is RpfDirectoryEntry && string.Equals(child.Name, name, StringComparison.OrdinalIgnoreCase));

        public override ArchiveEditItem Find(string path)
        {
            string normalized = EntryNames.NormalizedDirectory(path);
            return (normalized == "." ? archive.Root : archive.Find(normalized)) switch
            {
                null => ArchiveEditItem.None,
                RpfDirectoryEntry => ArchiveEditItem.Folder,
                _ => ArchiveEditItem.File,
            };
        }

        public override void AddFolder(string path) => archive.AddDirectory(path);

        public override void AddFile(string path, string source) => archive.AddFile(path, source);

        public override void Add(string path, byte[] data) => AddStandalone(archive, path, data);

        public override void Remove(string path)
        {
            string normalized = EntryNames.NormalizedDirectory(path);
            RpfEntry entry = (normalized == "." ? null : archive.Find(normalized)) is { Parent: not null } found
                ? found
                : throw new ArgumentException($"Could not find deletable archive item: {path}");
            archive.Remove(entry);
        }

        public override void Rename(string folder, string name, string newName)
        {
            RpfDirectoryEntry directory = Folder(folder) ?? throw new ArgumentException($"Could not find archive folder: {folder}");
            RpfEntry entry = directory.Children.FirstOrDefault(child => string.Equals(child.Name, name, StringComparison.Ordinal))
                ?? throw new ArgumentException($"Not found: {name}");
            entry.Name = newName;
        }
    }
}
