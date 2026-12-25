using HikariHopper.Core;
using HikariHopper.Rendering.World;
using HikariHopper.ViewModels;
using HikariHopper.Views;
using Avalonia.VisualTree;

namespace HikariHopper.Tests;

/// <summary>A world reads its game's archives for as long as it's shown: one about to change is let go of first.</summary>
[Collection(ExplorerCollection.Name)]
public sealed class WorldLetGoTests : ExplorerTestBase
{
    // A world that holds an archive of its game open, as GTA V's does, until it's closed.
    private sealed class HoldingWorld(string root, string archive) : WorldIndex(root, 0, new WorldLodGraph([]))
    {
        private readonly FileStream held = new(Path.Combine(root, archive), FileMode.Open, FileAccess.Read, FileShare.Read);

        public override WorldAsset LoadAsset(WorldAssetKey key) => throw new FileNotFoundException();

        public override Func<WorldLodNode, CancellationToken, WorldLodNode>? CreateGrass() => null;

        public override WorldFile? Locate(uint hash, byte extension) => null;

        public override string NameOf(uint hash) => $"0x{hash:X8}";

        public override Rendering.World.WorldEnvironment CreateEnvironment() => Rendering.World.WorldEnvironment.None;

        protected override void Close() => held.Dispose();
    }

    private string GameWithArchive()
    {
        string root = MakeGame();
        SaveArchive(Path.Combine(root, "x64a.rpf"), ("readme.txt", "game"));
        GameWorld.Builder = (path, _, _, _, _) => new HoldingWorld(path, "x64a.rpf");
        return root;
    }

    [AvaloniaFact]
    public void An_archive_the_world_reads_can_be_changed_and_the_world_is_made_again_when_its_shown()
    {
        string root = GameWithArchive();
        var session = new ExplorerSession();
        var window = new MainWindow { Width = 1360, Height = 840 };
        session.Attach(window);
        window.Show();
        ExplorerViewModel world = session.Tabs.ActiveBridge;
        world.OpenGame(root);
        Settle(session.Tabs);
        world.ShowWorld();
        WorldView? View() => window.GetVisualDescendants().OfType<WorkspaceView>().First().World;
        TestWait.Until(() => View()?.Streamer is not null, "the world to stream");
        WorldIndex shown = world.WorldIndex!;

        // Its files, in a tab beside it.
        session.Tabs.NewTab();
        ExplorerViewModel files = session.Tabs.ActiveBridge;
        files.OpenGame(root);
        Settle(session.Tabs);
        files.ActivateEntry(RowFor(files, "x64a.rpf"));
        Settle(session.Tabs);
        Assert.True(files.CreateEmptyRpf("new"));
        Settle(session.Tabs);

        Assert.Equal("Created new.rpf", files.Status);
        Assert.True(SavedEntryExists(Path.Combine(root, "x64a.rpf"), "new.rpf"));
        Assert.True(shown.WhenClosed.IsCompleted);
        // Nothing makes it again while no tab shows it.
        Assert.Null(world.WorldIndex);

        session.Tabs.ActivateTab(0);
        TestWait.Until(() => world.WorldIndex is { } made && made != shown, "the world made again");
        TestWait.Until(() => View()?.Streamer is not null, "the world to stream again");
        window.Close();
    }

    [Fact]
    public void Renaming_one_waits_for_a_streamer_that_still_reads_it()
    {
        string root = GameWithArchive();
        var world = GameWorld.ForGame(root, new Rpf7Keys(FakeCrypto));
        WorldIndex index = world.Load().GetAwaiter().GetResult();
        Assert.True(index.Hold());
        var target = new EntryCreationTarget(Directory: root);

        Task<string> renaming = Task.Run(() => EntryOperations.RenameAt(target, "x64a.rpf", "x64b.rpf"), TestContext.Current.CancellationToken);
        // One asked for meanwhile is made from the game as it is after.
        SpinWait.SpinUntil(() => world.IsIdle, 5000);
        Task<WorldIndex> again = world.Load();
        Assert.False(renaming.IsCompleted);
        Assert.False(again.IsCompleted);
        GameWorld.Builder = (path, _, _, _, _) => new HoldingWorld(path, "x64b.rpf");
        index.Release();

        Assert.Equal("x64b.rpf", renaming.GetAwaiter().GetResult());
        Assert.NotSame(index, again.GetAwaiter().GetResult());
        again.Result.Retire();
    }

    [Fact]
    public void A_file_that_isnt_an_archive_leaves_the_world_as_it_is()
    {
        string root = GameWithArchive();
        Write(Path.Combine(root, "notes.txt"), "notes");
        var world = GameWorld.ForGame(root, new Rpf7Keys(FakeCrypto));
        WorldIndex index = world.Load().GetAwaiter().GetResult();

        EntryOperations.RenameAt(new EntryCreationTarget(Directory: root), "notes.txt", "read me.txt");

        Assert.Same(index, world.Index);
        Assert.False(index.WhenClosed.IsCompleted);
        index.Retire();
    }

    [Fact]
    public void Red_Dead_Redemption_2s_world_closes_the_archives_it_read()
    {
        string path = Path.Combine(Work, "levels_1.rpf");
        NewArchive made = Rpf8Writer.Instance.FromFolder("levels_1.rpf", Path.GetDirectoryName(Write(Path.Combine(Work, "in", "readme.txt"), "game"))!);
        made.Save(path);
        var index = (Rdr2WorldIndex)EmptyWorld(Work);
        Assert.True(index.Reads.Read(path, [0], entry => entry.Record.LogicalSize) > 0);
        FileStream Alone() => new(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Throws<IOException>(() => Alone().Dispose());

        index.Release();

        Alone().Dispose();
    }
}
