using FiveFury;
using FiveFury.Rpf;
using FiveFury.Textures;
using FiveFury.Ytd;
using HikariHopper.Core;
using GameFormat = CommonFury.Textures.TextureFormat;

namespace HikariHopper.Tests;

/// <summary>An archive read through the format-neutral layer alone (<see cref="ArchiveNode"/>, <see cref="ArchiveEntry"/>).</summary>
public sealed class ArchiveLayerTests : IDisposable
{
    private readonly string scratch = Directory.CreateTempSubdirectory("hh-archives-").FullName;

    public void Dispose() => Directory.Delete(scratch, recursive: true);

    private static byte[] Ytd()
    {
        var dictionary = new TextureDictionary();
        dictionary.Textures.Add(new Texture("one", 4, 4, GameFormat.BC1Unorm, 1, new byte[8]));
        return new Ytd(dictionary, GameTarget.Legacy).Write();
    }

    // x.rpf: a folder with a resource and a binary file, and an RPF nested in it holding one file.
    private string Archive()
    {
        var nested = new RpfArchive("inner.rpf");
        nested.AddBinary("deep/note.txt", "inside"u8.ToArray());
        var archive = new RpfArchive("x.rpf");
        archive.AddResource("props/box.ytd", Ytd());
        archive.AddBinary("props/readme.txt", "hello"u8.ToArray());
        archive.AddBinary("inner.rpf", nested.Write());
        string path = Path.Combine(scratch, "x.rpf");
        archive.Save(path);
        return path;
    }

    [Fact]
    public void An_archive_lists_reads_and_nests_through_the_neutral_layer()
    {
        ArchiveNode root = ArchiveNode.OpenRoot(Archive(), null);
        try
        {
            Assert.Equal("RPF7", root.Format);
            Assert.Equal("RSC7", root.ResourceFormat);
            Assert.Same(Rpf7Writer.Instance, root.Writing);
            Assert.Equal("", root.RootDirectory.Path);
            Assert.True(root.RootDirectory.IsDirectory);

            // Every entry but the root, the folder's two files as listed, the same objects each time.
            Assert.Equal(["inner.rpf", "props", "props/box.ytd", "props/readme.txt"],
                root.EnumerateEntries().Select(entry => entry.Path).Order(StringComparer.Ordinal));
            Assert.DoesNotContain(root.RootDirectory, root.EnumerateEntries());
            ArchiveEntry props = root.DirectoryAt("props")!;
            Assert.Same(props, root.DirectoryAt("props/"));
            Assert.Equal(["box.ytd", "readme.txt"], props.Children.Select(entry => entry.Name).Order());
            Assert.Null(root.DirectoryAt("props/readme.txt"));

            ArchiveEntry ytd = root.EntryAt("props/box.ytd")!;
            Assert.True(ytd.IsResource);
            Assert.False(ytd.IsBinaryFile);
            Assert.True(ytd.Compressed);
            Assert.NotNull(ytd.ResourceVersion);
            Assert.Equal(Ytd(), ytd.Read());
            ArchiveEntry readme = root.EntryAt("props/readme.txt")!;
            Assert.True(readme.IsBinaryFile);
            Assert.Null(readme.ResourceVersion);
            Assert.Equal("hello"u8.ToArray(), readme.Read());
            Assert.Equal(5, readme.Size);

            // Into the nested archive, by its entry or by a path through it.
            ArchiveNode inner = root.OpenNested(root.EntryAt("inner.rpf")!);
            Assert.Same(inner, root.OpenNested(root.EntryAt("inner.rpf")!));
            Assert.Equal("inner.rpf", inner.Prefix);
            Assert.Same(root, inner.Root);
            var (owner, note) = root.FindEntry("inner.rpf/deep/note.txt")!.Value;
            Assert.Same(inner, owner);
            Assert.Equal("inner.rpf/deep/note.txt", owner.FullPath(note));
            Assert.Equal("inside"u8.ToArray(), note.Read());
            Assert.Throws<ArgumentException>(() => inner.OpenNested(readme));
            Assert.Throws<InvalidDataException>(() => root.OpenNested(ytd));
        }
        finally
        {
            root.Close();
        }
        Assert.True(root.IsClosed);
        Assert.True(root.Children.All(child => child.IsClosed));
    }

    [Fact]
    public void Each_game_gives_the_format_its_archives_start_with()
    {
        Assert.Equal(RpfArchive.Magic, new HikariHopper.Games.Gta5.Gta5Game().Archives.Magic);
        Assert.Equal(RedFury.Rpf.RpfHeader.Magic, new HikariHopper.Games.Rdr2.Rdr2Game().Archives.Magic);
        Assert.True(ArchiveFormat.IsArchive("folder/PACK.RpF"));
        Assert.False(ArchiveFormat.IsArchive("pack.rpf.bak"));
        Assert.Throws<ArgumentException>(() => GameCatalog.Register([.. GameCatalog.Modules, new HikariHopper.Games.Gta5.Gta5Game()]));
    }

    [Fact]
    public void A_new_archive_in_a_folder_is_made_by_the_folders_format_else_by_the_first_that_writes()
    {
        Assert.Same(Rpf7Writer.Instance, ArchiveWriting.Default);
        var writing = new MadeHere();
        Assert.Equal("made.rpf", EntryOperations.CreateEmptyRpfAt(new EntryCreationTarget(Directory: scratch, Writing: writing), "made"));
        Assert.Equal(["made.rpf"], writing.Created);
        Assert.Equal("made here", File.ReadAllText(Path.Combine(scratch, "made.rpf")));

        // Without one, GTA V's RPF7, as the explorer has always made them.
        EntryOperations.CreateEmptyRpfAt(new EntryCreationTarget(Directory: scratch), "plain");
        ArchiveNode plain = ArchiveNode.OpenRoot(Path.Combine(scratch, "plain.rpf"), null);
        try
        { Assert.Equal("RPF7", plain.Format); }
        finally
        { plain.Close(); }
    }

    // A format whose new archives say where they were made; it edits nothing.
    private sealed class MadeHere : ArchiveWriting
    {
        public List<string> Created { get; } = [];

        public override void Edit(string rootPath, ArchiveKeys? keys, string archivePrefix, Action<ArchiveEdit> edit) => throw new NotSupportedException();

        public override void Replace(string rootPath, ArchiveKeys? keys, string entryPath, byte[] data) => throw new NotSupportedException();

        public override NewArchive Create(string name)
        {
            Created.Add(name);
            return new Made();
        }

        public override NewArchive FromFolder(string name, string folder) => throw new NotSupportedException();

        public override NewArchive FromZip(string name, Stream zip) => throw new NotSupportedException();

        private sealed class Made : NewArchive
        {
            public override void Save(string path) => File.WriteAllText(path, "made here");

            public override byte[] Write() => "made here"u8.ToArray();
        }
    }

    [Theory]
    [InlineData(new byte[] { 0x50, 0x4B, 0x03, 0x04, 0, 0, 0, 0 })]
    [InlineData(new byte[] { 0x52, 0x50 })]
    [InlineData(new byte[0])]
    public void A_file_no_games_archives_start_as_is_none_of_theirs(byte[] start)
    {
        string path = Path.Combine(scratch, "other.rpf");
        File.WriteAllBytes(path, start);
        var thrown = Assert.Throws<InvalidDataException>(() => ArchiveNode.OpenRoot(path, null));
        Assert.Equal("other.rpf isn't an archive of a game HikariHopper reads", thrown.Message);
    }
}
