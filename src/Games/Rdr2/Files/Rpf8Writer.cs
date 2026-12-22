using System.IO.Compression;
using RedFury.Rpf;
using Hash32 = CommonFury.Hashing.Hash32;
using HikariHopper.Core;

namespace HikariHopper.Games.Rdr2.Files;

/// <summary>
/// Red Dead Redemption 2's RPF8 archives, written through RedFury (<see cref="Rpf8ArchiveNode"/>). An edit opens the root
/// archive afresh, takes its files by their paths, changes them, and rebuilds the root, every edited nested archive in
/// it, and atomically replaces the file. Files left alone keep their stored bytes; RedFury writes the tables unencrypted
/// and unsigned. The names written are kept (<see cref="Rdr2Names"/>), as RPF8 stores only their hashes.
/// </summary>
public sealed class Rpf8Writer : ArchiveWriting
{
    /// <summary>The one writer, the format's (<see cref="ArchiveFormat.Writing"/>).</summary>
    public static Rpf8Writer Instance { get; } = new();

    private Rpf8Writer()
    {
    }

    public override void Edit(string rootPath, ArchiveKeys? keys, string archivePrefix, Action<ArchiveEdit> edit) =>
        Rewrite(rootPath, keys, root => edit(root.NestedAt(archivePrefix)));

    public override void Replace(string rootPath, ArchiveKeys? keys, string entryPath, byte[] data) =>
        Rewrite(rootPath, keys, root =>
        {
            var (contents, path) = root.Holding(entryPath);
            if (contents.Find(path) != ArchiveEditItem.File)
                throw new ArgumentException($"Could not find archive entry: {entryPath}");
            contents.Remove(path);
            contents.Add(path, data);
        });

    public override NewArchive Create(string name) => new New(new Contents(null, []));

    public override NewArchive FromFolder(string name, string folder)
    {
        var contents = new Contents(null, []);
        string root = Path.GetFullPath(folder);
        foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            contents.AddFile(Path.GetRelativePath(root, file).Replace('\\', '/'), file);
        return new New(contents);
    }

    public override NewArchive FromZip(string name, Stream zip)
    {
        var contents = new Contents(null, []);
        using var archive = new ZipArchive(zip, ZipArchiveMode.Read, leaveOpen: true);
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            string path = entry.FullName.Replace('\\', '/').Trim('/');
            if (path.Length == 0 || entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
                continue;
            using Stream input = entry.Open();
            using var buffer = new MemoryStream();
            input.CopyTo(buffer);
            contents.Add(path, buffer.ToArray());
        }
        return new New(contents);
    }

    private sealed class New(Contents contents) : NewArchive
    {
        public override void Save(string path)
        {
            List<string> names = [];
            contents.Build(names).Save(path);
            Rdr2Names.Learn(names);
        }

        public override byte[] Write()
        {
            List<string> names = [];
            byte[] written = contents.Build(names).Write();
            Rdr2Names.Learn(names);
            return written;
        }
    }

    // Each edit reads the root afresh and replaces it whole, so two at once would lose the first one's change.
    private static readonly Lock EditGate = new();

    private static void Rewrite(string rootPath, ArchiveKeys? keys, Action<Contents> edit)
    {
        lock (EditGate)
        {
            string path = Path.GetFullPath(rootPath);
            string staging = Path.Combine(Path.GetDirectoryName(path)!, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
            List<string> names = [];
            try
            {
                var sessions = new List<RpfArchive>();
                try
                {
                    RpfArchive archive = RpfArchive.Open(path, (keys as Rdr2Keys ?? Rdr2Keys.Bundled).Crypto);
                    sessions.Add(archive);
                    var root = new Contents(archive, sessions);
                    edit(root);
                    RpfBuild build = root.Build(names).Build();
                    using var output = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    build.Write(OperationProgress.Current.Track(output, new FileInfo(path).Length, Path.GetFileName(path)));
                    output.Flush(flushToDisk: true);
                }
                finally
                {
                    foreach (RpfArchive session in sessions)
                        session.Dispose();
                }
                // The last moment to stop: after this the archive is the new one.
                OperationProgress.Current.Check();
                File.Move(staging, path, overwrite: true);
            }
            finally
            {
                if (File.Exists(staging))
                    File.Delete(staging);
            }
            Rdr2Names.Learn(names);
        }
    }

    // An RPF8 archive's files by their paths within it, as the explorer shows them (Rpf8ArchiveNode), being changed. RPF8
    // has no folders, only files whose names hold paths: a folder is there while a file is in it, so one added and left
    // empty can't be kept.
    private sealed class Contents : ArchiveEdit
    {
        private readonly RpfArchive? archive;
        // Every archive session the edit opened, its nested archives' too, closed once it is written.
        private readonly List<RpfArchive> sessions;
        private readonly List<Item> items = [];
        private readonly HashSet<string> folders = new(StringComparer.OrdinalIgnoreCase);

        // A file: as stored, read from somewhere, or a nested archive being edited; made under its path when built.
        private sealed class Item(string path, Func<string, RpfFile> make, RpfEntry? entry = null)
        {
            public string Path { get; set; } = path;
            public Func<string, RpfFile> Make { get; } = make;
            public RpfEntry? Entry { get; } = entry;
            public Contents? Nested { get; set; }
            // Untouched, it keeps its stored name, which needn't be one known.
            public bool Moved { get; set; }
        }

        // An archive's files, or none for a new one.
        public Contents(RpfArchive? archive, List<RpfArchive> sessions)
        {
            this.archive = archive;
            this.sessions = sessions;
            if (archive is not null)
                Take(ArchiveDirectory.Build(archive.Entries, Rdr2Names.Index), "");
        }

        private void Take(ArchiveDirectory directory, string folder)
        {
            foreach (ArchiveDirectory child in directory.Directories)
                Take(child, Join(folder, child.Name));
            foreach (ArchiveFile file in directory.Files)
            {
                RpfEntry entry = file.Entry;
                items.Add(new Item(Join(folder, file.Name), path => RpfFile.FromStored(entry, path), entry));
            }
        }

        /// <summary>The archive at <paramref name="prefix"/>, a path of nested archives from this one; this one for none.</summary>
        public Contents NestedAt(string prefix)
        {
            var (contents, rest) = Holding(prefix);
            if (rest.Length == 0)
                return contents;
            return contents.Open(rest) ?? throw new ArgumentException($"Could not find nested archive: {prefix}");
        }

        /// <summary>The archive holding the file at <paramref name="entryPath"/>, through nested archives, and its path in it.</summary>
        public (Contents Contents, string Path) Holding(string entryPath)
        {
            string[] parts = entryPath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            Contents current = this;
            int start = 0;
            for (int i = 0; i < parts.Length - 1; i++)
            {
                string path = string.Join('/', parts[start..(i + 1)]);
                if (current.Open(path) is { } nested)
                {
                    current = nested;
                    start = i + 1;
                }
            }
            return (current, string.Join('/', parts[start..]));
        }

        // The nested archive at path, opened for editing; null when there's none there.
        private Contents? Open(string path)
        {
            if (!path.EndsWith(".rpf", StringComparison.OrdinalIgnoreCase) || ItemAt(path) is not { } item)
                return null;
            if (item.Nested is { } open)
                return open;
            if (item.Entry is not { } entry)
                return null;
            RpfArchive session = entry.OpenArchive();
            sessions.Add(session);
            var nested = new Contents(session, sessions);
            item.Nested = nested;
            return nested;
        }

        // RPF8 can store multiple entries under the same displayed path. A path alone
        // cannot identify which one to change, including when opening a nested archive.
        private Item? ItemAt(string path)
        {
            Item? match = null;
            foreach (Item item in items)
            {
                if (!string.Equals(item.Path, path, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (match is not null)
                    throw new ArgumentException($"Multiple archive entries share the path {path}. The archive was left unchanged.");
                match = item;
            }
            return match;
        }

        /// <summary>The archive as RedFury writes it, adding the names it gives files to <paramref name="names"/>.</summary>
        public RpfBuilder Build(List<string> names)
        {
            foreach (string folder in folders)
                if (!items.Any(item => item.Path.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase)))
                    throw new ArgumentException($"Red Dead Redemption 2's archives keep no empty folders: {Path.GetFileName(folder)} needs a file in it");
            var builder = new RpfBuilder { MetadataValue = archive?.Header.MetadataValue ?? 0 };
            foreach (Item item in items)
            {
                RpfFile file = item.Nested is { } nested
                    // An archive's own name leaves its suffix for the extension, as RedFury names one (RpfFile.FromPath).
                    ? RpfFile.FromArchive(Hash32.FromFileStem(item.Path[..^".rpf".Length]), nested.Build(names))
                    : item.Entry is { } entry && !item.Moved ? RpfFile.FromStored(entry) : item.Make(item.Path);
                if ((item.Entry is null || item.Moved) && file.Name.Name is { } name)
                    names.Add(name);
                builder.Files.Add(file);
            }
            return builder;
        }

        public override IReadOnlyList<string>? Names(string folder)
        {
            string prefix = Prefix(folder);
            if (prefix.Length > 0 && Find(folder) != ArchiveEditItem.Folder)
                return null;
            var names = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string path in items.Select(item => item.Path).Concat(folders))
                if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && path.Length > prefix.Length)
                {
                    string rest = path[prefix.Length..];
                    string name = rest.Contains('/') ? rest[..rest.IndexOf('/')] : rest;
                    if (seen.Add(name))
                        names.Add(name);
                }
            return names;
        }

        public override bool HoldsFolder(string folder, string name)
        {
            string path = Join(Normalized(folder), name);
            return Find(path) == ArchiveEditItem.Folder;
        }

        public override ArchiveEditItem Find(string path)
        {
            string normalized = Normalized(path);
            if (normalized.Length == 0)
                return ArchiveEditItem.Folder;
            bool file = ItemAt(normalized) is not null;
            string under = normalized + "/";
            bool folder = items.Any(item => item.Path.StartsWith(under, StringComparison.OrdinalIgnoreCase))
                || folders.Any(folder => string.Equals(folder, normalized, StringComparison.OrdinalIgnoreCase) || folder.StartsWith(under, StringComparison.OrdinalIgnoreCase));
            if (file && folder)
                throw new ArgumentException($"A file and folder share the path {path}. The archive was left unchanged.");
            return file ? ArchiveEditItem.File : folder ? ArchiveEditItem.Folder : ArchiveEditItem.None;
        }

        public override void AddFolder(string path)
        {
            string normalized = Normalized(path);
            if (Find(normalized) == ArchiveEditItem.None)
                folders.Add(normalized);
        }

        public override void AddFile(string path, string source)
        {
            string normalized = Normalized(path);
            string full = System.IO.Path.GetFullPath(source);
            items.Add(new Item(normalized, at => RpfFile.FromPath(at, full)));
        }

        public override void Add(string path, byte[] data)
        {
            string normalized = Normalized(path);
            items.Add(new Item(normalized, at => RpfFile.FromPath(at, data)));
        }

        public override void Remove(string path)
        {
            string normalized = Normalized(path);
            if (normalized.Length == 0 || Find(normalized) == ArchiveEditItem.None)
                throw new ArgumentException($"Could not find deletable archive item: {path}");
            string under = normalized + "/";
            items.RemoveAll(item => string.Equals(item.Path, normalized, StringComparison.OrdinalIgnoreCase)
                || item.Path.StartsWith(under, StringComparison.OrdinalIgnoreCase));
            folders.RemoveWhere(folder => string.Equals(folder, normalized, StringComparison.OrdinalIgnoreCase)
                || folder.StartsWith(under, StringComparison.OrdinalIgnoreCase));
        }

        public override void Rename(string folder, string name, string newName)
        {
            string from = Join(Normalized(folder), name), to = Join(Normalized(folder), newName);
            if (Find(from) == ArchiveEditItem.None)
                throw new ArgumentException($"Could not find archive item: {from}");
            foreach (Item item in items)
            {
                string? moved = Moved(item.Path, from, to);
                if (moved is null)
                    continue;
                if (item.Nested is not null && !moved.EndsWith(".rpf", StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException($"{name} is an archive, and stays one");
                // A file keeps its kind: a stored one is renamed only to a name of its kind (RpfFile.FromStored).
                item.Make(moved);
                item.Path = moved;
                item.Moved = true;
            }
            foreach (string pending in folders.ToList())
                if (Moved(pending, from, to) is { } moved)
                {
                    folders.Remove(pending);
                    folders.Add(moved);
                }
        }

        private static string? Moved(string path, string from, string to) =>
            string.Equals(path, from, StringComparison.OrdinalIgnoreCase) ? to
            : path.StartsWith(from + "/", StringComparison.OrdinalIgnoreCase) ? to + path[from.Length..]
            : null;

        private static string Normalized(string path) => EntryNames.NormalizedDirectory(path) is var normalized && normalized == "." ? "" : normalized;

        private static string Prefix(string folder) => Normalized(folder) is { Length: > 0 } normalized ? normalized + "/" : "";

        private static string Join(string folder, string name) => folder.Length == 0 ? name : $"{folder}/{name}";
    }
}
