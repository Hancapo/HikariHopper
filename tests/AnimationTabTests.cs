using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using CommonFury.Hashing;
using FiveFury;
using HikariHopper.Games.Gta5.Files;
using HikariHopper.Games.Gta5.Rendering;
using HikariHopper.Rendering.Animation;
using HikariHopper.ViewModels;
using HikariHopper.Views;
using HikariHopper.Views.Controls;

namespace HikariHopper.Tests;

/// <summary>A dictionary of animation clips in a tab of its own: the objects it animates, played one at a time.</summary>
[Collection(ExplorerCollection.Name)]
public sealed class AnimationTabTests : ExplorerTestBase
{
    private readonly MainWindow window = new() { Width = 1400, Height = 860 };
    private readonly ExplorerSession session = new();

    private ExplorerTabsViewModel Tabs => session.Tabs;

    private ExplorerViewModel Active => Tabs.ActiveBridge;

    private ModelPage Page => session.AnimationPageOf(Active)!;

    private AnimationPanel Panel => Page.Animations!;

    private string Strip() => string.Join(' ', Tabs.Tabs.Select(tab => (tab == Active ? ">" : "") + tab.TabTitle + (tab.IsTemporary ? "~" : "")));

    // A post and a mast beside their clips, a flag the game keeps elsewhere, and characters' clips.
    private ExplorerViewModel Open()
    {
        MakeGame();
        byte[] model = new FiveFury.Ydr.Ydr(ModelAnimationTests.Signs(), GameTarget.Legacy).Write();
        foreach (string name in new[] { "post.ydr", "mast.ydr", "still.ydr", "props/flag.ydr" })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(Work, name))!);
            File.WriteAllBytes(Path.Combine(Work, name), model);
        }
        File.WriteAllBytes(Path.Combine(Work, "a_props.ycd"), ModelAnimationTests.Slide("post", "mast", "flag"));
        File.WriteAllBytes(Path.Combine(Work, "b_people.ycd"), ModelAnimationTests.Slide("walk", "idle_a"));
        File.WriteAllBytes(Path.Combine(Work, "c_broken.ycd"), [1, 2, 3]);
        GameTextures.Builder = (_, _, _) =>
        {
            var tables = new GameTextures.Tables();
            foreach (string name in new[] { "flag", "lamp" })
                tables.Clips[new Hash32(name).Value] = ("a_props.ycd", $"props/{name}.ydr");
            return tables;
        };
        session.Attach(window);
        window.Show();
        Active.OpenGame(Work);
        Settle(Active);
        TestWait.Pump(50);
        return Active;
    }

    private void Activate(ExplorerViewModel folder, string name)
    {
        folder.ActivateEntry(RowFor(folder, name));
        Loaded();
    }

    private void Loaded()
    {
        TestWait.Pump(50);
        if (session.AnimationPageOf(Active) is { } page)
        {
            TestWait.Until(() => page.AnimationsRead.IsCompleted, "the clips read");
            TestWait.Until(() => page.ObjectShown.IsCompleted && page.Viewer!.Reading.IsCompleted, "the object read");
        }
        else if (session.ModelPageOf(Active)?.Viewer is { } viewer)
            TestWait.Until(() => viewer.Reading.IsCompleted, "the model read");
        TestWait.Pump(50);
    }

    private void Press(PhysicalKey key)
    {
        window.KeyPressQwerty(key, RawInputModifiers.None);
        window.KeyReleaseQwerty(key, RawInputModifiers.None);
        Loaded();
    }

    [AvaloniaFact]
    public void It_lists_the_objects_it_animates_and_plays_the_one_picked()
    {
        Activate(Open(), "a_props.ycd");
        Assert.Equal("Home >a_props.ycd~", Strip());
        Assert.True(Active.Shows3D);
        // Those beside it and the game's own, but none it has no clip for.
        Assert.Equal(["flag", "mast", "post"], Panel.Lines.Select(line => line.Name));
        Assert.Equal("Filter 3 objects", Panel.Filter.PlaceholderText);
        Assert.Equal(("flag", true, false, "2.0 s"), Panel.Rows.First().Said);
        Assert.Equal("flag", Panel.Picked!.Name);
        ModelViewer flag = Page.Viewer!;
        Assert.Equal((2, true), (flag.Motion!.Duration, flag.PlaybackOverlay.IsWanted));
        // The list is all there is beside it.
        Assert.Null(TopLevel.GetTopLevel(flag.Details));
        Assert.False(flag.PickAt(new(.2f, .2f, 3), -System.Numerics.Vector3.UnitZ));

        Panel.Click(Panel.Lines[2], twice: false);
        Loaded();
        Assert.Equal("post", Panel.Picked!.Name);
        Assert.Equal([false, false, true], Panel.Rows.Select(row => row.Marked));
        Assert.NotSame(flag, Page.Viewer);
        Assert.True(flag.Closing);
        Assert.NotNull(Page.Viewer!.Motion);

        Panel.Filter.Text = "ma";
        TestWait.Pump(20);
        Assert.Equal(["mast"], Panel.Lines.Select(line => line.Name));
        session.Tabs.CloseTab(1);
        Assert.Equal(">Home", Strip());
    }

    [AvaloniaFact]
    public void A_second_click_opens_the_model_and_leaves_the_list()
    {
        Activate(Open(), "a_props.ycd");
        Panel.Click(Panel.Lines[1], twice: true);
        Loaded();
        Assert.Equal("Home a_props.ycd >mast.ydr~", Strip());
        Tabs.ActivateTab(1);
        // One of the game's, from where the game keeps it.
        Panel.Click(Panel.Lines[0], twice: true);
        Loaded();
        Assert.Equal("Home a_props.ycd >flag.ydr~", Strip());
        Assert.NotNull(session.ModelPageOf(Active)!.Viewer!.Surfaces);
    }

    [AvaloniaFact]
    public void One_that_animates_no_object_lists_its_clips()
    {
        Activate(Open(), "a_props.ycd");
        ModelPage page = Page;
        Press(PhysicalKey.PageDown);
        Assert.Equal("Home >b_people.ycd~", Strip());
        Assert.Same(page, Page);
        Assert.Equal(["idle_a", "walk"], Panel.Lines.Select(line => line.Name));
        Assert.Equal("Filter 2 clips", Panel.Filter.PlaceholderText);
        Assert.Equal((true, "No objects to play it on"), (page.NoteHost.IsVisible, page.NoteText.Text));
        Assert.Null(page.Viewer!.Motion);
        Panel.Click(Panel.Lines[0], twice: true);
        Assert.Null(Panel.Picked);

        Press(PhysicalKey.PageDown);
        Assert.Equal("Home >c_broken.ycd~", Strip());
        Assert.Equal(("It can't be read", 0), (page.NoteText.Text, Panel.Lines.Count));
        // Round to the first, whose view is back.
        Press(PhysicalKey.PageDown);
        Assert.False(page.NoteHost.IsVisible);
        Assert.NotNull(page.Viewer!.Motion);
        // Another kind of file takes the tab, and its page goes.
        Tabs.ActivateTab(0);
        Activate(Active, "still.ydr");
        Assert.Equal("Home >still.ydr~", Strip());
        Assert.Null(session.AnimationPageOf(Active));
    }

    [AvaloniaFact]
    public void A_clip_of_the_heist_map_plays_on_the_model_as_it_was()
    {
        static uint Hash(string name) => new Hash32(name).Value;
        var models = GtaAnimation.WithHeist([new(Hash("tug"), "a.rpf/tug.ydr"), new(Hash("fan"), "a.rpf/fan.ydr"), new(Hash("hei_fan"), "b.rpf/hei_fan.ydr")]).ToDictionary();
        Assert.Equal("a.rpf/tug.ydr", models[Hash("hei_tug")]);
        // One it has of its own is played on that.
        Assert.Equal(("b.rpf/hei_fan.ydr", "a.rpf/fan.ydr"), (models[Hash("hei_fan")], models[Hash("fan")]));
    }

    [AvaloniaFact]
    public void A_model_beside_it_is_taken_before_the_games_own()
    {
        static uint Hash(string name) => new Hash32(name).Value;
        SceneAnimation animation = ModelAnimationTests.Clip();
        IReadOnlyList<AnimatedObject> objects = AnimationContents.Match(["wheel.yft", "wheel.ydr", "rock.ydr"],
            [new(Hash("wheel"), "x64a.rpf/wheel.ydr"), new(Hash("fan"), "x64a.rpf/fan.yft"), new(Hash("rock"), "x64a.rpf/rock.ydr")], Hash,
            name => name == Hash("rock") ? null : animation, path => [(byte)path.Length]);
        Assert.Equal([("fan.yft", "x64a.rpf/fan.yft"), ("wheel.yft", null)], objects.Select(item => (item.File, item.GamePath)));
        Assert.Equal([16], objects[0].Read!());
        Assert.Null(objects[1].Read);
    }
}
