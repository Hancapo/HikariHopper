using Avalonia.Headless.XUnit;
using CommonFury.Textures;
using HikariHopper.Rendering;
using HikariHopper.ViewModels;
using Texture = FiveFury.Textures.Texture;

namespace HikariHopper.Tests;

// A drawable's embedded textures edited from the 3D viewer: each save in the texture editor goes into the viewer's
// drawable, an unsaved change the viewer writes with its shader values when it is saved.
public sealed class ViewerTexturesTests
{
    private static Texture Diffuse(int size, string name = "tri_d") =>
        new(name, size, size, TextureFormat.BC1Unorm, 1, new byte[size * size / 2]);

    private static byte[] Triangle(int size, string name = "tri_d") => TestDrawables.Triangle(diffuse: Diffuse(size, name));

    private static void Wait(Task task)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!task.IsCompleted && clock.ElapsedMilliseconds < 10_000)
            TestWait.Pump(10);
        Assert.True(task.IsCompletedSuccessfully);
    }

    private static Views.ModelViewer Open(string name, byte[] data, Action<byte[]> write, Action<EmbeddedTextures> textures)
    {
        var viewer = new Views.ModelViewer(new ModelFile(name, data) { SaveTarget = new SaveTarget(write), OpenTextures = textures });
        Wait(viewer.Reading);
        return viewer;
    }

    [AvaloniaFact]
    public void A_drawables_textures_saved_in_the_editor_are_an_unsaved_change_written_by_its_save()
    {
        EmbeddedTextures? asked = null;
        byte[]? written = null;
        Views.ModelViewer viewer = Open("tri.ydr", Triangle(4), bytes => written = bytes, textures => asked = textures);
        Assert.False(viewer.HasUnsavedChanges);

        // The editor opens the drawable as the viewer reads it; its save comes back as the drawable with 8-pixel textures.
        Assert.True(viewer.OpenTextures());
        Assert.Equal("tri.ydr", asked!.Name);
        Assert.Null(asked.Textures);
        byte[] saved = Triangle(8);
        asked.Saved(new SavedDocument([.. ModelContent.EmbeddedTextures("tri.ydr", saved)], saved));
        Wait(viewer.TexturesSaved);
        Assert.Equal(8, viewer.Surfaces!.Materials.Single().Gta().Diffuse!.Width);
        Assert.True(viewer.HasUnsavedChanges);
        Assert.Equal(("tri.ydr", true), (viewer.DocumentName, viewer.Dirty));
        Assert.Null(written);

        Assert.True(viewer.Command('S'));
        Wait(viewer.Saving);
        Assert.True(viewer.Saving.Result, viewer.StatusText.Text);
        Assert.Equal(8, ModelContent.EmbeddedTextures("tri.ydr", written!).Single().Width);
        Assert.False(viewer.HasUnsavedChanges);
        Assert.Equal(("tri.ydr", false), (viewer.DocumentName, viewer.Dirty));

        // Opened again, the editor has what the viewer saved.
        Assert.True(viewer.OpenTextures());
        Assert.Equal(written, asked.Data);
    }

    [AvaloniaFact]
    public void A_save_while_the_textures_are_read_in_writes_them_as_read_and_shows_them()
    {
        EmbeddedTextures? asked = null;
        byte[]? written = null;
        Views.ModelViewer viewer = Open("tri.ydr", Triangle(4), bytes => written = bytes, textures => asked = textures);
        Assert.True(viewer.OpenTextures());
        // Renamed and bigger, and saved at once, before the drawable is read again with it.
        byte[] saved = Triangle(8, "tri_x");
        asked!.Saved(new SavedDocument([.. ModelContent.EmbeddedTextures("tri.ydr", saved)], saved,
            new Dictionary<string, string> { ["tri_d"] = "tri_x" }));
        Assert.True(viewer.Command('S'));
        Wait(viewer.Saving);
        Assert.True(viewer.Saving.Result, viewer.StatusText.Text);
        // Written as read again: its material refers to the texture by its new name; and shown with it.
        FiveFury.Ydr.Ydr file = FiveFury.Ydr.Ydr.Read(written!);
        Assert.Equal("tri_x", file.Drawable.Materials.Single().GetParameters().Single(value => value.Texture is not null).Texture!.Name);
        Assert.Equal(8, viewer.Surfaces!.Materials.Single().Gta().Diffuse!.Width);
        Assert.False(viewer.HasUnsavedChanges);
    }

    [AvaloniaFact]
    public void A_dictionarys_textures_saved_in_the_editor_are_written_into_its_drawables_and_open_again_as_changed()
    {
        var dictionary = new FiveFury.Ydd.Ydd(FiveFury.GameTarget.Legacy);
        dictionary.Drawables.Add(new FiveFury.Ydd.YddEntry(new CommonFury.Hashing.Hash32("tri"), FiveFury.Ydr.Ydr.Read(Triangle(4)).Drawable));
        EmbeddedTextures? asked = null;
        byte[]? written = null;
        Views.ModelViewer viewer = Open("tri.ydd", dictionary.Write(), bytes => written = bytes, textures => asked = textures);

        Assert.True(viewer.OpenTextures());
        Assert.Null(asked!.Textures);
        Texture edited = Diffuse(16);
        asked.Saved(new SavedDocument([Textures.TextureTestKit.Read(edited)], []));
        Wait(viewer.TexturesSaved);
        Assert.Same(Textures.TextureTestKit.Read(edited), viewer.Surfaces!.Materials.Single().Gta().Diffuse);
        Assert.True(viewer.HasUnsavedChanges);

        // The editor opens them as changed, not as the file has them.
        Assert.True(viewer.OpenTextures());
        Assert.Same(Textures.TextureTestKit.Read(edited), Assert.Single(asked.Textures!));

        Assert.True(viewer.Save());
        Wait(viewer.Saving);
        Assert.True(viewer.Saving.Result, viewer.StatusText.Text);
        Assert.Equal(16, ModelContent.EmbeddedTextures("tri.ydd", written!).Single().Width);
        Assert.False(viewer.HasUnsavedChanges);
    }

    [Fact]
    public void Renames_go_from_the_names_read_so_putting_the_textures_in_again_changes_nothing_more()
    {
        DrawableScene scene = ModelContent.Read("tri.ydr", Triangle(4)).Surfaces!;
        FiveFury.Textures.TextureReference Reference() => scene.Gta().Sources.SelectMany(material => material.GetParameters())
            .Select(value => value.Texture).OfType<FiveFury.Textures.TextureReference>().Single();
        Texture swapped = Diffuse(4, "tri_b"), other = Diffuse(4, "tri_d");
        var swap = new Dictionary<string, string> { ["tri_d"] = "tri_b", ["tri_b"] = "tri_d" };

        // Two names swapped: the material follows its texture to its new name, and again, as a save tried again after
        // one that failed puts them in, it stays there rather than swap back.
        scene.Saving!.PutTextures!([Textures.TextureTestKit.Read(swapped), Textures.TextureTestKit.Read(other)], swap);
        Assert.Same(swapped, Reference().EmbeddedTexture);
        scene.Saving!.PutTextures!([Textures.TextureTestKit.Read(swapped), Textures.TextureTestKit.Read(other)], swap);
        Assert.Same(swapped, Reference().EmbeddedTexture);

        // Written so, the names it has now are what later renames go from.
        scene.Saving!.SettleTextureNames!();
        scene.Saving!.PutTextures!([Textures.TextureTestKit.Read(swapped), Textures.TextureTestKit.Read(other)], null);
        Assert.Same(swapped, Reference().EmbeddedTexture);

        // Its texture taken out, it refers to it by name, as the texture editor writes it; put back, it's embedded again.
        scene.Saving!.PutTextures!([Textures.TextureTestKit.Read(other)], null);
        Assert.Null(Reference().EmbeddedTexture);
        Assert.Equal("tri_b", Reference().Name);
        Texture back = Diffuse(8, "tri_b");
        scene.Saving!.PutTextures!([Textures.TextureTestKit.Read(back), Textures.TextureTestKit.Read(other)], null);
        Assert.Same(back, Reference().EmbeddedTexture);
    }

    [Fact]
    public void A_texture_the_editor_renamed_takes_the_place_of_the_one_the_file_still_names()
    {
        Texture renamed = Diffuse(8, "tri_x");
        var lookup = new TextureLookup([], [], [Textures.TextureTestKit.Read(renamed)]) { Renamed = new Dictionary<string, string> { ["tri_d"] = "tri_x" } };
        Assert.Same(Textures.TextureTestKit.Read(renamed), lookup.Override("tri_d"));
        Assert.Same(Textures.TextureTestKit.Read(renamed), lookup.Override("tri_x"));
        Assert.Null(lookup.Override("tri_n"));
    }

    [Fact]
    public void Textures_put_into_drawables_take_the_place_of_theirs_by_name_drop_the_rest_and_add_the_new_to_the_first()
    {
        FiveFury.Drawables.Drawable first = FiveFury.Ydr.Ydr.Read(Triangle(4)).Drawable;
        first.TextureDictionary!.Textures.Add(Diffuse(4, "tri_n"));
        FiveFury.Drawables.Drawable second = FiveFury.Ydr.Ydr.Read(Triangle(4)).Drawable;
        Texture bigger = Diffuse(8), added = Diffuse(4, "tri_s");

        GtaModelFormat.PutEmbedded([first, second], [Textures.TextureTestKit.Read(bigger), Textures.TextureTestKit.Read(added)]);

        // tri_d is the 8-pixel one in both; tri_n, no longer among them, is gone; tri_s is added to the first.
        Assert.Equal(["tri_d", "tri_s"], first.TextureDictionary!.Textures.Select(texture => texture.Name));
        Assert.Same(bigger, first.TextureDictionary.Textures[0]);
        Assert.Same(bigger, Assert.Single(second.TextureDictionary!.Textures));
    }
}
