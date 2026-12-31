using HikariHopper.Core;

namespace HikariHopper.Tests;

// A read-only game with one file per archive. The entire .bundle is the content of note.txt.
internal sealed partial class SampleGame() : GameModule(new SupportedGame("sample", "Sample Game", "Sample",
    [new("sample", "", "Sample.exe", "gameRoots/sample", "#77CCFF")]), "M2 2 H14 V14 H2 Z")
{
    private sealed record Keys : ArchiveKeys;

    public override bool IsInstallation(string root, GameEditionInfo edition) =>
        base.IsInstallation(root, edition) || Directory.EnumerateFiles(root, "Sample-*.bundle")
            .Any(path => new FileInfo(path).Length > 0);

    public override LoadedGame Load(string root, GameEditionInfo edition) => new(root, edition.Id, new Keys());

    public override ArchiveFormat Archives { get; } = new(".bundle", null, (path, keys) => new Bundle(path, keys));

    private sealed class Bundle(string path, ArchiveKeys? keys) : ArchiveNode(null, null, path, keys)
    {
        private ArchiveEntry? root;

        public override string Name => Path.GetFileName(SourcePath)!;
        public override string Format => "Bundle";
        public override string Platform => "PC";
        public override string Encryption => "None";
        public override string ResourceFormat => "None";
        public override ArchiveEntry RootDirectory => root ??= new Entry(this, "", [new Entry(this, "note.txt", [])]);
        public override IEnumerable<ArchiveEntry> EnumerateEntries() => RootDirectory.Children;
        public override ArchiveEntry? EntryAt(string name) =>
            EnumerateEntries().FirstOrDefault(entry => entry.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

        protected override ArchiveNode ReadNested(ArchiveEntry entry) => throw new InvalidDataException("No nested bundles");
        protected override void ReleaseFile() { }
    }

    private sealed class Entry(ArchiveNode node, string name, IReadOnlyList<ArchiveEntry> children) : ArchiveEntry(node)
    {
        public override string Name => name;
        public override string Path => name;
        public override bool IsDirectory => name.Length == 0;
        public override IReadOnlyList<ArchiveEntry> Children => children;
        public override long LogicalSize => IsDirectory ? 0 : new FileInfo(Node.SourcePath!).Length;
        public override long StoredSize => LogicalSize;
        public override bool Compressed => false;
        public override bool IsResource => false;
        public override int? ResourceVersion => null;
        public override byte[] Read() => File.ReadAllBytes(Node.SourcePath!);
        public override void CopyTo(Stream output)
        {
            using var file = File.OpenRead(Node.SourcePath!);
            file.CopyTo(output);
        }
    }
}
