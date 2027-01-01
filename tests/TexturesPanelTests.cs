using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Hikari;
using HikariHopper.Rendering;
using HikariHopper.Textures;
using HikariHopper.ViewModels;
using HikariHopper.Views;
using Texture = FiveFury.Textures.Texture;

namespace HikariHopper.Tests;

/// <summary>The textures a model carries, in the details beside it: listed, changed as the model's own, and shown large.</summary>
public sealed class TexturesPanelTests : IDisposable
{
    // The next viewer opens at the parts, as it does the first time.
    public void Dispose() => Core.AppSettings.SetInt("models/details", 0);

    private static Texture Diffuse(string name, int size = 4) => new(name, size, size, CommonFury.Textures.TextureFormat.BC1Unorm, 1, new byte[size * size / 2]);

    private static DictionaryTexture Read(string name, int size = 4) => Textures.TextureTestKit.Read(Diffuse(name, size));

    private static void Wait(Func<bool> done)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!done() && clock.ElapsedMilliseconds < 10_000)
            TestWait.Pump(10);
        Assert.True(done());
    }

    // The change given to the model, and the model drawn with it.
    private static void Settle(ModelViewer viewer)
    {
        Wait(() => !viewer.Textures.Modified && !viewer.Textures.OperationBusy);
        Wait(() => viewer.TexturesShown.IsCompleted);
    }

    private static ModelViewer Open(byte[] ydr, SaveTarget? target = null)
    {
        var viewer = new ModelViewer(new ModelFile("tri.ydr", ydr) { SaveTarget = target ?? new SaveTarget(_ => { }) });
        Wait(() => viewer.Reading.IsCompleted);
        return viewer;
    }

    private static ModelViewer Open(string texture = "tri_d", Action<byte[]>? write = null) =>
        Open(TestDrawables.Triangle(diffuse: Diffuse(texture)), new SaveTarget(write ?? (_ => { })));

    private static void Save(ModelViewer viewer)
    {
        Assert.True(viewer.Save(), viewer.StatusText.Text);
        Wait(() => viewer.Saving.IsCompleted);
        Assert.True(viewer.Saving.Result, viewer.StatusText.Text);
    }

    // What the drawable's material calls its texture, and whether that is one of its own.
    private static (string? Name, bool Own) Named(byte[] ydr)
    {
        FiveFury.Textures.TextureReference reference = FiveFury.Ydr.Ydr.Read(ydr).Drawable.Materials.Single().GetParameters().Single(value => value.Texture is not null).Texture!;
        return (reference.Name, reference.EmbeddedTexture is not null);
    }

    private static string[] Names(ModelViewer viewer) => [.. viewer.Textures.TexturesModel.Select(item => item.Name)];

    [AvaloniaFact]
    public void A_change_is_the_models_own_undone_and_saved_with_it()
    {
        byte[]? written = null;
        ModelViewer viewer = Open(write: bytes => written = bytes);
        Assert.True(viewer.OpenTextures());
        Assert.Equal(DetailsTab.Textures, viewer.Details.Tab);
        Assert.Equal(["tri_d"], Names(viewer));

        viewer.Textures.SelectTexture(0);
        Assert.True(viewer.Textures.RenameSelected("tri_x"));
        Settle(viewer);
        Assert.True(viewer.HasUnsavedChanges);
        Assert.True(viewer.Textures.TexturesModel[0].Modified);
        Assert.Equal(["tri_x"], viewer.Details.Textures.Picked);
        // Its material follows it to its new name.
        Assert.Equal("tri_x", Assert.Single(viewer.Surfaces!.TexturesNamed!(0)).Name);
        Assert.Equal("", viewer.Location);

        Assert.True(viewer.Command('Z'));
        Settle(viewer);
        Assert.Equal(["tri_d"], Names(viewer));
        Assert.Equal(["tri_d"], viewer.Details.Textures.Picked);
        Assert.False(viewer.HasUnsavedChanges);
        Assert.False(viewer.Textures.TexturesModel[0].Modified);

        Assert.True(viewer.Command('Y'));
        Settle(viewer);
        Assert.Equal(["tri_x"], Names(viewer));
        Save(viewer);
        Assert.Equal(("tri_x", true), Named(written!));
        Assert.False(viewer.HasUnsavedChanges);
        Assert.False(viewer.Textures.TexturesModel[0].Modified);

        // Undone once saved, it is a change again, from the name the file has now.
        Assert.True(viewer.Command('Z'));
        Settle(viewer);
        Assert.True(viewer.HasUnsavedChanges);
        Save(viewer);
        Assert.Equal(("tri_d", true), Named(written!));
    }

    [AvaloniaFact]
    public void The_last_texture_can_go_and_a_model_with_none_be_given_some()
    {
        byte[]? written = null;
        ModelViewer viewer = Open(write: bytes => written = bytes);
        viewer.OpenTextures();
        viewer.Textures.SelectTexture(0);
        Assert.True(viewer.Textures.RemoveSelected());
        Settle(viewer);
        Assert.Equal(DetailsTab.Textures, viewer.Details.Tab);
        Assert.Contains("no textures of its own", viewer.Details.Textures.None);
        Save(viewer);
        Assert.Null(FiveFury.Ydr.Ydr.Read(written!).Drawable.TextureDictionary);
        Assert.Equal(("tri_d", false), Named(written!));

        // Opened with none, its tab is there to add them; the material finds the one of its name.
        ModelViewer bare = Open(written!, new SaveTarget(bytes => written = bytes));
        Assert.Equal("1 texture not found", bare.Location);
        Assert.True(bare.OpenTextures());
        bare.TakeTextures([Read("tri_d", 8)]);
        Settle(bare);
        Assert.Equal("", bare.Location);
        Assert.Equal(8, bare.Surfaces!.Materials.Single().Gta().Diffuse!.Width);
        Save(bare);
        Assert.Equal(8, ModelContent.EmbeddedTextures("tri.ydr", written!).Single().Width);
    }

    [AvaloniaFact]
    public void The_texture_picked_says_what_uses_it_and_outlines_it_while_its_tab_is_open()
    {
        ModelViewer viewer = Open();
        viewer.OpenTextures();
        Assert.Empty(viewer.Viewport.Picked);
        viewer.Textures.SelectTexture(0);
        TextureUse use = Assert.Single(viewer.Details.Textures.Properties.Uses);
        Assert.Equal("Diffuse", use.Role);
        Assert.Equal([0], use.Parts);
        Assert.Equal([0], viewer.Viewport.Picked);
        Assert.Equal(("4 × 4", "1 mip"), (viewer.Details.Textures.Properties.Said.Size, viewer.Details.Textures.Properties.Said.Mips));

        // Another tab outlines what is picked in it.
        viewer.Details.Show(DetailsTab.Parts);
        Assert.Empty(viewer.Viewport.Picked);
        viewer.Details.Show(DetailsTab.Textures);
        Assert.Equal([0], viewer.Viewport.Picked);

        // One nothing on the model names.
        viewer.TakeTextures([Read("tri_d"), Read("spare")]);
        viewer.Textures.ShowModelAgain([Read("tri_d"), Read("spare")]);
        viewer.Textures.SelectTexture(1);
        Assert.Empty(viewer.Details.Textures.Properties.Uses);
        Assert.Empty(viewer.Viewport.Picked);
    }

    [AvaloniaFact]
    public void A_click_on_the_model_picks_the_texture_of_the_part()
    {
        ModelViewer viewer = Open();
        viewer.OpenTextures();
        var above = new System.Numerics.Vector3(.2f, .2f, 5);
        Assert.True(viewer.PickAt(above, -System.Numerics.Vector3.UnitZ));
        Assert.Equal(["tri_d"], viewer.Details.Textures.Picked);
        Assert.False(viewer.PickAt(above with { X = 50 }, -System.Numerics.Vector3.UnitZ));
        Assert.Empty(viewer.Details.Textures.Picked);
    }

    [AvaloniaFact]
    public void Enter_shows_the_texture_large_and_escape_the_model_again()
    {
        ModelViewer viewer = Open();
        viewer.OpenTextures();
        TexturesPanel panel = viewer.Details.Textures;
        // Nothing picked, nothing to show.
        Assert.False(panel.HandleKey(Key.Enter, KeyModifiers.None));
        viewer.Textures.SelectTexture(0);
        Assert.True(panel.HandleKey(Key.Enter, KeyModifiers.None));
        Assert.True(viewer.TextureLarge);
        // The model's own keys wait for it.
        Assert.False(viewer.Shortcut('X'));
        viewer.Escape();
        Assert.False(viewer.TextureLarge);
        // Its own mark closes it too.
        viewer.ShowTexture(true);
        viewer.Stage.CloseButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.False(viewer.TextureLarge);

        // Gone, there is nothing left to show large.
        viewer.ShowTexture(true);
        Assert.True(viewer.Textures.RemoveSelected());
        Settle(viewer);
        Assert.False(viewer.TextureLarge);
    }

    [AvaloniaFact]
    public void A_texture_changed_while_a_save_is_written_is_a_change_from_what_was_saved()
    {
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        byte[]? written = null;
        ModelViewer viewer = Open(write: bytes =>
        {
            entered.Set();
            release.Wait(10_000);
            written = bytes;
        });
        viewer.OpenTextures();
        viewer.Textures.SelectTexture(0);
        viewer.Textures.RenameSelected("tri_x");
        Settle(viewer);
        Assert.True(viewer.Save());
        Wait(() => entered.IsSet);
        viewer.Textures.RenameSelected("tri_y");
        Settle(viewer);
        release.Set();
        Wait(() => viewer.Saving.IsCompleted);
        Settle(viewer);
        Assert.Equal(("tri_x", true), Named(written!));
        Assert.True(viewer.HasUnsavedChanges);
        Assert.Equal("tri_y", Assert.Single(viewer.Surfaces!.TexturesNamed!(0)).Name);

        Save(viewer);
        Assert.Equal(("tri_y", true), Named(written!));
        Assert.False(viewer.HasUnsavedChanges);
    }

    [AvaloniaFact]
    public void Textures_that_cant_go_back_into_the_model_are_only_to_look_at_and_extract()
    {
        var textures = new TextureViewerViewModel();
        var panel = new TexturesPanel(textures);
        textures.ShowModel("rock.ydr", TextureSet.Gta5([Diffuse("rock")], FiveFury.GameTarget.Legacy), null);
        textures.SelectTexture(0);
        Assert.True(panel.Available);
        Assert.False(panel.AddButton.IsVisible);
        Assert.True(textures.CanExtractSelection && textures.CanCopyImage);
        Assert.False(textures.CanEditSingle || textures.CanEditSelection || textures.CanRemove || textures.CanImportImages);
        Assert.False(panel.HandleKey(Key.Delete, KeyModifiers.None));
        // With none, there is nothing to open the tab for.
        textures.ShowModel("rock.ydr", TextureSet.Gta5(Array.Empty<Texture>(), FiveFury.GameTarget.Legacy), null);
        Assert.False(panel.Available);
    }

    [AvaloniaFact]
    public void The_tabs_are_icons_with_how_many_and_the_one_open_is_named()
    {
        ModelViewer viewer = Open();
        viewer.Details.Width = 288;
        viewer.OpenTextures();
        Assert.Equal([("", "1"), ("", ""), ("", ""), ("Textures", "1")], viewer.Details.Switch.Sides.Select(side => (side.Text, side.Note)));
        Assert.Equal([true, false, false, true], viewer.Details.Switch.Sides.Select(side => side.IsEnabled));
        Assert.True(viewer.Details.Switch.Sides.Sum(side => side.Width) <= 288 - 16 - 4);
        // In less room only the one open says how many, and in the least only the icons are left.
        viewer.Details.Width = 190;
        Assert.Equal([("", ""), ("", ""), ("", ""), ("Textures", "1")], viewer.Details.Switch.Sides.Select(side => (side.Text, side.Note)));
        viewer.Details.Width = 160;
        Assert.All(viewer.Details.Switch.Sides, side => Assert.Equal(("", ""), (side.Text, side.Note)));
        Assert.True(viewer.Details.Switch.Sides.Sum(side => side.Width) <= 160 - 16 - 4);
    }

    [AvaloniaFact]
    public void Its_tools_ask_over_the_window_and_its_rows_say_what_each_texture_is()
    {
        ModelViewer viewer = Open();
        var window = new Window { Width = 900, Height = 700, Content = viewer };
        window.Show();
        viewer.OpenTextures();
        TestWait.Pump(50);
        TexturesPanel panel = viewer.Details.Textures;
        Assert.Equal(("tri_d", "4 × 4", "DXT1", false), Assert.Single(panel.Rows).Said);
        panel.Click(viewer.Textures.TexturesModel[0], KeyModifiers.None, twice: false);
        Assert.True(Assert.Single(panel.Rows).Marked);

        Assert.True(panel.HandleKey(Key.F2, KeyModifiers.None));
        var rename = Assert.IsType<TextureRenameDialog>(panel.Dialogs.Tool);
        Assert.True(rename.IsOpen && ModalOverlay.IsOpen(window));
        rename.Close();
        Wait(() => panel.Dialogs.Tool is null);
        window.Close();
    }
}
