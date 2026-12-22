using System.Buffers.Binary;
using System.Globalization;
using DogsFury.Archives;
using DogsFury.Models;
using DogsFury.Worlds;

using HikariHopper.Core;

namespace HikariHopper.Games.WatchDogs;

/// <summary>
/// A Watch Dogs FAT archive (a <c>.fat</c> index and the <c>.dat</c> beside it), read through DogsFury. FAT stores no
/// names, only their hashes: its folders are rebuilt from the name lists (<see cref="WatchDogsNames"/>), and an entry
/// whose name isn't on them shows at the root as its hash and any recognised extension. Read only.
/// </summary>
public sealed class FatArchiveNode : ArchiveNode
{
    /// <summary>The first four bytes of a FAT index, read as a little-endian number ("3TAF").</summary>
    public const uint Magic = 0x46415433;

    private readonly FatArchive archive;
    private readonly FatEntryNode root;
    private readonly List<FatEntryNode> all = [];
    private readonly Dictionary<string, FatEntryNode> byPath = new(StringComparer.OrdinalIgnoreCase);

    private FatArchiveNode(FatArchive archive, string name, string sourcePath, WatchDogsKeys keys)
        : base(null, null, sourcePath, keys)
    {
        this.archive = archive;
        Name = name;
        root = Build(keys.Names);
    }

    public override string Name { get; }

    public override string Format => "FAT3";

    public override string Platform => archive.Platform switch
    {
        FatPlatform.Win64 => "PC",
        FatPlatform.Any => "Any",
        var other => $"0x{(int)other:X2}",
    };

    public override string Encryption => "None";

    public override string ResourceFormat => "—";

    public override ArchiveEntry RootDirectory => root;

    /// <summary>Opens a root archive with the names of <paramref name="keys"/>, else the default name lists.</summary>
    public static new FatArchiveNode OpenRoot(string path, ArchiveKeys? keys)
    {
        WatchDogsKeys watchDogs = keys as WatchDogsKeys ?? WatchDogsKeys.Default;
        string full = Path.GetFullPath(path);
        FatArchive opened = FatArchive.Open(full);
        try
        {
            return new FatArchiveNode(opened, Path.GetFileName(full), full, watchDogs);
        }
        catch
        {
            opened.Dispose();
            throw;
        }
    }

    public override IEnumerable<ArchiveEntry> EnumerateEntries() => all;

    public override ArchiveEntry? EntryAt(string path)
    {
        string key = path.Replace('\\', '/').Trim('/');
        if (byPath.TryGetValue(key, out var entry))
            return entry;
        // Paths copied before the lists shipped used a bare hash, even for files now in a folder.
        if (key.Length == 10 && key.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            && uint.TryParse(key.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint hash)
            && Keys is WatchDogsKeys keys && keys.Names.TryGetPath(hash, out string? resolved))
            return byPath.GetValueOrDefault(resolved.Replace('\\', '/'));
        return null;
    }

    protected override ArchiveNode ReadNested(ArchiveEntry entry) =>
        throw new InvalidDataException($"{entry.Name} can't hold a nested archive: FAT archives don't nest");

    protected override void ReleaseFile() => archive.Dispose();

    private FatEntryNode Build(WatchDogsNames names)
    {
        var top = new Folder("", "");
        // Reading a compressed entry requires decoding it in full. Bound the work even on an
        // unfamiliar archive, and visit neighbouring entries together in the DAT.
        int probes = 1024, remaining = 64 << 20;
        foreach (FatEntry entry in archive.EntriesInDataOrder())
        {
            if (!names.TryGetPath(entry.NameHash, out string? path))
            {
                string extension = "";
                int bytes = Math.Max(entry.Size, entry.StoredSize);
                if (probes > 0 && entry.Size >= 4 && bytes <= Math.Min(remaining, 8 << 20))
                {
                    probes--;
                    remaining -= bytes;
                    extension = Identify(entry);
                }
                top.Files.Add(($"0x{entry.NameHash:X8}{extension}", entry));
                continue;
            }
            string[] parts = path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            Folder folder = top;
            for (int i = 0; i < parts.Length - 1; i++)
                folder = folder.Child(parts[i]);
            folder.Files.Add((parts[^1], entry));
        }
        return Directory(top);
    }

    private string Identify(FatEntry entry)
    {
        try
        {
            var data = archive.Read(entry.NameHash);
            return BinaryPrimitives.ReadUInt32LittleEndian(data) switch
            {
                WatchDogsScene.Magic => ".xbg",
                0x474D4950 => ".xbgmip",
                0x00584254 => ".xbt",
                0x004D4154 => ".material.bin",
                0x4643626E => ".fcb",
                0x42544348 => ".cbatch",
                RealTreeFile.Magic => ".rtx",
                LowResolutionRoadFile.Magic => ".lgfx",
                HighResolutionRoadFile.Magic => ".hgfx",
                _ => "",
            };
        }
        catch (Exception error) when (error is InvalidDataException or NotSupportedException or IOException)
        {
            // Keep the hash browsable even when the content can't be read.
            return "";
        }
    }

    // Folders, then files, each by name: the index is in hash order, which means nothing to a reader.
    private FatEntryNode Directory(Folder folder)
    {
        var entry = new FatEntryNode(this, folder.Name, folder.Path, null);
        if (folder.Path.Length > 0)
            Add(entry);
        var children = new List<ArchiveEntry>();
        foreach (Folder child in folder.Folders.Values.OrderBy(child => child.Name, StringComparer.OrdinalIgnoreCase))
            children.Add(Directory(child));
        foreach (var (name, file) in folder.Files.OrderBy(file => file.Name, StringComparer.OrdinalIgnoreCase))
        {
            var node = new FatEntryNode(this, name, Join(folder.Path, name), file);
            Add(node);
            if (folder.Path.Length == 0 && name.Length > 10 && name.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                byPath.TryAdd($"0x{file.NameHash:X8}", node);
            children.Add(node);
        }
        entry.SetChildren(children);
        return entry;
    }

    private void Add(FatEntryNode entry)
    {
        all.Add(entry);
        byPath.TryAdd(entry.Path, entry);
    }

    private static string Join(string folder, string name) => folder.Length == 0 ? name : $"{folder}/{name}";

    private sealed class Folder(string name, string path)
    {
        public string Name { get; } = name;

        public string Path { get; } = path;

        public Dictionary<string, Folder> Folders { get; } = new(StringComparer.OrdinalIgnoreCase);

        public List<(string Name, FatEntry Entry)> Files { get; } = [];

        // Lists spell some folders in more than one case; they are one folder, named as first seen.
        public Folder Child(string child)
        {
            if (!Folders.TryGetValue(child, out Folder? folder))
                Folders[child] = folder = new Folder(child, Join(Path, child));
            return folder;
        }
    }

    private sealed class FatEntryNode(FatArchiveNode node, string name, string path, FatEntry? file) : ArchiveEntry(node)
    {
        private IReadOnlyList<ArchiveEntry> children = [];

        public FatEntry? File { get; } = file;

        public override string Name { get; } = name;

        public override string Path { get; } = path;

        public override bool IsDirectory => File is null;

        public override IReadOnlyList<ArchiveEntry> Children => children;

        public void SetChildren(IReadOnlyList<ArchiveEntry> list) => children = list;

        public override long LogicalSize => File?.Size ?? 0;

        public override long StoredSize => File?.StoredSize ?? 0;

        public override bool Compressed => File is { Compression: not FatCompression.None };

        public override bool IsResource => false;

        public override int? ResourceVersion => null;

        public override byte[] Read()
        {
            if (File is not { } file)
                throw new ArgumentException($"Cannot read a directory as a file: {Name}");
            try
            {
                return ((FatArchiveNode)Node).archive.Read(file.NameHash);
            }
            catch (NotSupportedException error)
            {
                throw new InvalidDataException($"DogsFury could not decode {Name}: {error.Message}", error);
            }
        }
    }
}
