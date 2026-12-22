using System.IO.Compression;
using HikariHopper.Core;
using RedFury.Resources;
using RedFury.Rpf;

namespace HikariHopper.Tests;

/// <summary>Red Dead Redemption 2's archives written through RedFury: new ones, and edits of ones on disk.</summary>
[Collection(ExplorerCollection.Name)]
public sealed class Rpf8WriterTests : ExplorerTestBase
{
    private static readonly byte[] Drawable = new Rsc8Resource(new Rsc8Header(0xA2, 0, 255, 0, 0x1A, 0x12), new byte[32]).Write();

    // Every file in the archive at path, by its path, nested archives' files under theirs; as the explorer names them.
    private static Dictionary<string, byte[]> Read(string path, Rdr2Crypto? crypto = null)
    {
        using RpfArchive archive = RpfArchive.Open(path, crypto);
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        Collect(archive, "", files);
        return files;
    }

    private static void Collect(RpfArchive archive, string prefix, Dictionary<string, byte[]> files)
    {
        void Walk(ArchiveDirectory directory, string folder)
        {
            foreach (ArchiveDirectory child in directory.Directories)
                Walk(child, folder + child.Name + "/");
            foreach (ArchiveFile file in directory.Files)
            {
                if (file.Name.EndsWith(".rpf", StringComparison.OrdinalIgnoreCase))
                {
                    using RpfArchive nested = file.Entry.OpenArchive();
                    Collect(nested, prefix + folder + file.Name + "/", files);
                }
                else
                    files[prefix + folder + file.Name] = file.Entry.Record.IsResource ? file.Entry.ReadResource().Write() : file.Entry.Read();
            }
        }
        Walk(ArchiveDirectory.Build(archive.Entries, Rdr2Names.Index), "");
    }

    private string Saved(params (string Path, byte[] Data)[] files)
    {
        string path = Path.Combine(Work, "x.rpf");
        Rpf8Writer.Instance.Edit(Create(path), null, "", edit =>
        {
            foreach (var (name, data) in files)
                edit.Add(name, data);
        });
        return path;
    }

    private static string Create(string path)
    {
        Rpf8Writer.Instance.Create(Path.GetFileName(path)).Save(path);
        return path;
    }

    [Fact]
    public void A_new_archive_keeps_its_files_resources_and_names()
    {
        string path = Saved(("data/readme.txt", "hello"u8.ToArray()), ("stream/bench.ydr", Drawable));
        Dictionary<string, byte[]> files = Read(path);
        Assert.Equal(["data/readme.txt", "stream/bench.ydr"], files.Keys.Order());
        Assert.Equal("hello"u8.ToArray(), files["data/readme.txt"]);
        // A resource is stored as one, under its extension.
        Assert.Equal(Drawable, files["stream/bench.ydr"]);
        using (RpfArchive archive = RpfArchive.Open(path))
            Assert.Single(archive.Entries, entry => entry.Record.IsResource);
        // The names written are kept for the next time the archive is read.
        Assert.Contains("data/readme.txt", File.ReadAllText(Rdr2Names.File));
    }

    [Fact]
    public void A_failed_name_list_write_keeps_the_saved_archive_and_the_names_in_memory()
    {
        Rdr2Names.File = Directory.CreateDirectory(Path.Combine(Work, "not-a-file")).FullName;
        string path = Saved(("hikari/added.txt", "new"u8.ToArray()));
        Assert.Equal("new"u8.ToArray(), Read(path)["hikari/added.txt"]);
        Rpf8Writer.Instance.Edit(path, null, "", edit => edit.Rename("hikari", "added.txt", "renamed.txt"));
        Assert.Equal("new"u8.ToArray(), Read(path)["hikari/renamed.txt"]);
    }

    [Fact]
    public void An_edit_renames_removes_and_replaces_files_keeping_the_rest()
    {
        string path = Saved(("a.txt", "a"u8.ToArray()), ("folder/b.txt", "b"u8.ToArray()), ("folder/c.txt", "c"u8.ToArray()), ("d.ydr", Drawable));
        Rpf8Writer.Instance.Edit(path, null, "", edit =>
        {
            Assert.Equal(ArchiveEditItem.Folder, edit.Find("folder"));
            edit.Rename("", "a.txt", "renamed.txt");
            edit.Rename("", "folder", "moved");
            edit.Remove("moved/c.txt");
        });
        Rpf8Writer.Instance.Replace(path, null, "moved/b.txt", "new"u8.ToArray());
        Dictionary<string, byte[]> files = Read(path);
        Assert.Equal(["d.ydr", "moved/b.txt", "renamed.txt"], files.Keys.Order());
        Assert.Equal("a"u8.ToArray(), files["renamed.txt"]);
        Assert.Equal("new"u8.ToArray(), files["moved/b.txt"]);
        Assert.Equal(Drawable, files["d.ydr"]);
    }

    [Fact]
    public void Ambiguous_edits_leave_every_entry_untouched()
    {
        string path = Saved(("a.txt", "one"u8.ToArray()), ("a.txt", "two"u8.ToArray()),
            ("b", "file"u8.ToArray()), ("b/c.txt", "child"u8.ToArray()));
        byte[] before = File.ReadAllBytes(path);
        var writer = Rpf8Writer.Instance;
        Assert.Throws<ArgumentException>(() => writer.Replace(path, null, "a.txt", "new"u8.ToArray()));
        Assert.Throws<ArgumentException>(() => writer.Edit(path, null, "", edit => edit.Remove("A.txt")));
        Assert.Throws<ArgumentException>(() => writer.Edit(path, null, "", edit => edit.Rename("", "a.txt", "other.txt")));
        Assert.Throws<ArgumentException>(() => writer.Edit(path, null, "", edit => edit.Remove("b")));
        Assert.Equal(before, File.ReadAllBytes(path));

        writer.Edit(path, null, "", edit => edit.Add("unrelated.txt", "ok"u8.ToArray()));
        using var archive = RpfArchive.Open(path);
        Assert.Equal(5, archive.Entries.Count);
    }

    [Fact]
    public void Editing_inside_duplicate_nested_archives_is_refused()
    {
        byte[] inner = Rpf8Writer.Instance.Create("inner.rpf").Write();
        string path = Saved(("inner.rpf", inner), ("inner.rpf", inner));
        byte[] before = File.ReadAllBytes(path);
        Assert.Throws<ArgumentException>(() => Rpf8Writer.Instance.Edit(path, null, "inner.rpf", edit => edit.Add("file.txt", [1])));
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    [Fact]
    public void An_archive_inside_another_is_edited_in_place()
    {
        byte[] inner = Rpf8Writer.Instance.Create("inner.rpf").Write();
        string path = Saved(("top.txt", "top"u8.ToArray()), ("mods/inner.rpf", inner));
        Rpf8Writer.Instance.Edit(path, null, "mods/inner.rpf", edit => edit.Add("deep/x.txt", "x"u8.ToArray()));
        Rpf8Writer.Instance.Replace(path, null, "mods/inner.rpf/deep/x.txt", "y"u8.ToArray());
        Dictionary<string, byte[]> files = Read(path);
        Assert.Equal(["mods/inner.rpf/deep/x.txt", "top.txt"], files.Keys.Order());
        Assert.Equal("y"u8.ToArray(), files["mods/inner.rpf/deep/x.txt"]);
    }

    [Fact]
    public void An_empty_folder_is_refused_rather_than_lost()
    {
        string path = Saved(("a.txt", "a"u8.ToArray()));
        byte[] before = File.ReadAllBytes(path);
        var error = Assert.Throws<ArgumentException>(() => Rpf8Writer.Instance.Edit(path, null, "", edit => edit.AddFolder("empty")));
        Assert.Contains("empty needs a file in it", error.Message);
        Assert.Equal(before, File.ReadAllBytes(path));
        // With a file in it, it's kept.
        Rpf8Writer.Instance.Edit(path, null, "", edit =>
        {
            edit.AddFolder("full");
            edit.Add("full/f.txt", "f"u8.ToArray());
        });
        Assert.Contains("full/f.txt", Read(path).Keys);
    }

    [Fact]
    public void An_edited_copy_of_one_of_the_games_archives_keeps_every_file_it_had()
    {
        string game = TestGames.Rdr2();
        var keys = (Rdr2Keys)RpfProvider.LoadGame(game).Keys;
        // The smallest of the game's own archives, which are encrypted, copied: the game's are never changed.
        FileInfo smallest = new DirectoryInfo(game).EnumerateFiles("*.rpf").OrderBy(file => file.Length).First();
        string path = Path.Combine(Work, smallest.Name);
        smallest.CopyTo(path);
        Dictionary<string, byte[]> before = Read(path, keys.Crypto);
        Assert.NotEmpty(before);

        Rpf8Writer.Instance.Edit(path, keys, "", edit => edit.Add("hikari/added.txt", "added"u8.ToArray()));
        Dictionary<string, byte[]> after = Read(path, keys.Crypto);
        Assert.Equal("added"u8.ToArray(), after["hikari/added.txt"]);
        after.Remove("hikari/added.txt");
        Assert.Equal(before.Keys.Order(), after.Keys.Order());
        Assert.All(before, file => Assert.True(file.Value.AsSpan().SequenceEqual(after[file.Key]), file.Key));
    }

    [Fact]
    public void A_new_archive_is_made_from_a_folder_or_a_zip()
    {
        string folder = Directory.CreateDirectory(Path.Combine(Trash, "pack", "stream")).Parent!.FullName;
        File.WriteAllBytes(Path.Combine(folder, "stream", "bench.ydr"), Drawable);
        File.WriteAllText(Path.Combine(folder, "readme.txt"), "hello");
        string fromFolder = Path.Combine(Work, "folder.rpf");
        Rpf8Writer.Instance.FromFolder("folder.rpf", folder).Save(fromFolder);
        Assert.Equal(["readme.txt", "stream/bench.ydr"], Read(fromFolder).Keys.Order());

        using var zip = new MemoryStream();
        using (var writer = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
        {
            writer.CreateEntry("empty/");
            using (Stream entry = writer.CreateEntry("data/readme.txt").Open())
                entry.Write("zipped"u8);
        }
        zip.Position = 0;
        string fromZip = Path.Combine(Work, "zip.rpf");
        File.WriteAllBytes(fromZip, Rpf8Writer.Instance.FromZip("zip.rpf", zip).Write());
        Dictionary<string, byte[]> files = Read(fromZip);
        Assert.Equal("zipped"u8.ToArray(), Assert.Single(files).Value);
    }
}
