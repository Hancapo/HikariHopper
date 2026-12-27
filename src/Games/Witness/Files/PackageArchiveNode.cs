using HikariHopper.Core;
using Witfury.Archives;

namespace HikariHopper.Games.Witness;

/// <summary>
/// The Witness' data-pc.zip, or one of the .pkg files stored in it, read through Witfury: both are ZIP files, and a
/// package is read where it lies in the archive. Read only.
/// </summary>
public sealed class PackageArchiveNode : ArchiveNode
{
    /// <summary>The first four bytes of a ZIP file, read as a little-endian number ("PK\3\4").</summary>
    public const uint Magic = 0x04034B50;

    private readonly PackageArchive archive;
    private readonly PackageEntryNode root;
    private readonly List<PackageEntryNode> all = [];
    private readonly Dictionary<string, PackageEntryNode> byPath = new(StringComparer.OrdinalIgnoreCase);

    private PackageArchiveNode(PackageArchive archive, string name, ArchiveNode? parent, ArchiveEntry? entry, string? sourcePath, ArchiveKeys? keys)
        : base(parent, entry, sourcePath, keys)
    {
        this.archive = archive;
        Name = name;
        root = Build();
    }

    public override string Name { get; }

    public override string Format => "ZIP";

    public override string Platform => "PC";

    public override string Encryption => "None";

    public override string ResourceFormat => "—";

    public override ArchiveEntry RootDirectory => root;

    public static new PackageArchiveNode OpenRoot(string path, ArchiveKeys? keys)
    {
        string full = Path.GetFullPath(path);
        PackageArchive opened = PackageArchive.Open(full);
        try
        {
            return new PackageArchiveNode(opened, Path.GetFileName(full), null, null, full, keys as WitnessKeys ?? new WitnessKeys());
        }
        catch
        {
            opened.Dispose();
            throw;
        }
    }

    public override IEnumerable<ArchiveEntry> EnumerateEntries() => all;

    public override ArchiveEntry? EntryAt(string path) => byPath.GetValueOrDefault(path.Replace('\\', '/').Trim('/'));

    protected override ArchiveNode ReadNested(ArchiveEntry entry) => entry is PackageEntryNode { File: { } file }
        ? new PackageArchiveNode(archive.OpenPackage(file), entry.Name, this, entry, null, Keys)
        : throw new InvalidDataException($"{entry.Name} can't hold a nested archive");

    protected override void ReleaseFile() => archive.Dispose();

    // The folders the names give, before the files, each by name.
    private PackageEntryNode Build()
    {
        var top = new PackageEntryNode(this, "", "", null);
        foreach (PackageEntry file in archive.Entries.OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase))
        {
            string path = file.Name.Replace('\\', '/').Trim('/');
            int slash = path.LastIndexOf('/');
            var entry = new PackageEntryNode(this, path[(slash + 1)..], path, file);
            if (!byPath.TryAdd(path, entry))
                continue;
            all.Add(entry);
            Folder(slash < 0 ? "" : path[..slash]).Add(entry);
        }
        top.Sort();
        foreach (PackageEntryNode entry in all)
            entry.Sort();
        return top;

        PackageEntryNode Folder(string path)
        {
            if (path.Length == 0)
                return top;
            if (byPath.TryGetValue(path, out PackageEntryNode? known))
                return known;
            int slash = path.LastIndexOf('/');
            var folder = new PackageEntryNode(this, path[(slash + 1)..], path, null);
            byPath.Add(path, folder);
            all.Add(folder);
            Folder(slash < 0 ? "" : path[..slash]).Add(folder);
            return folder;
        }
    }

    private sealed class PackageEntryNode(PackageArchiveNode node, string name, string path, PackageEntry? file) : ArchiveEntry(node)
    {
        private readonly List<ArchiveEntry> children = [];

        public PackageEntry? File { get; } = file;

        public override string Name { get; } = name;

        public override string Path { get; } = path;

        public override bool IsDirectory => File is null;

        public override IReadOnlyList<ArchiveEntry> Children => children;

        public void Add(ArchiveEntry entry) => children.Add(entry);

        // Folders first; the files were added by name.
        public void Sort()
        {
            if (children.Count == 0)
                return;
            ArchiveEntry[] sorted = [.. children.OrderBy(entry => !entry.IsDirectory).ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)];
            children.Clear();
            children.AddRange(sorted);
        }

        public override long LogicalSize => File?.Size ?? 0;

        public override long StoredSize => File?.StoredSize ?? 0;

        public override bool Compressed => File is { IsCompressed: true };

        public override bool IsResource => false;

        public override int? ResourceVersion => null;

        public override byte[] Read() => File is { } file ? ((PackageArchiveNode)Node).archive.Read(file)
            : throw new ArgumentException($"Cannot read a directory as a file: {Name}");
    }
}
