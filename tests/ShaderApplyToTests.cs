using System.Numerics;
using Avalonia.Headless.XUnit;
using CommonFury.Assets;
using FiveFury;
using FiveFury.Drawables;
using HikariHopper.Rendering;
using HikariHopper.Tests.Textures;
using HikariHopper.ViewModels;

namespace HikariHopper.Tests;

public sealed class ShaderApplyToTests
{
    // Two triangles side by side, each a model of its own, drawn with one shader entry: the left at 0..1, the right at 2..3.
    private static byte[] Pair()
    {
        var builder = new DrawableBuilder { Name = "pair" };
        builder.Materials.Add(new DrawableMaterialInput { Name = "surface", Shader = "normal_spec" });
        foreach (float x in new[] { 0f, 2f })
        {
            var model = new DrawableModelInput();
            model.Meshes.Add(new DrawableMeshInput([new(x, 0, 0), new(x + 1, 0, 0), new(x, 1, 0)], [0, 1, 2], "surface"));
            builder.Models.Add(model);
        }
        return new FiveFury.Ydr.Ydr(builder.Build(GameTarget.Legacy), GameTarget.Legacy).Write();
    }

    // The pair with a texture of its own, as many pixels across as asked.
    private static byte[] TexturedPair(int size, string texture = "pair_d")
    {
        var builder = new DrawableBuilder { Name = "pair" };
        var material = new DrawableMaterialInput { Name = "surface", Shader = "normal_spec" };
        material.Textures["DiffuseSampler"] = new FiveFury.Textures.TextureReference(
            new FiveFury.Textures.Texture(texture, size, size, CommonFury.Textures.TextureFormat.BC1Unorm, 1, new byte[size * size / 2]));
        builder.Materials.Add(material);
        foreach (float x in new[] { 0f, 2f })
        {
            var mesh = new DrawableMeshInput([new(x, 0, 0), new(x + 1, 0, 0), new(x, 1, 0)], [0, 1, 2], "surface");
            mesh.SetChannel(CommonFury.Vertices.VertexSemantic.TexCoord0, [new(0, 0, 0, 0), new(1, 0, 0, 0), new(0, 1, 0, 0)]);
            var model = new DrawableModelInput();
            model.Meshes.Add(mesh);
            builder.Models.Add(model);
        }
        return new FiveFury.Ydr.Ydr(builder.Build(GameTarget.Legacy), GameTarget.Legacy).Write();
    }

    private static void Wait(Task task)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!task.IsCompleted && clock.ElapsedMilliseconds < 10_000)
            TestWait.Pump(10);
        Assert.True(task.IsCompletedSuccessfully);
    }

    private static Views.ModelViewer Open(byte[] ydr, SaveTarget? target = null, Action<EmbeddedTextures>? textures = null)
    {
        var viewer = new Views.ModelViewer(new ModelFile("pair.ydr", ydr) { SaveTarget = target, OpenTextures = textures });
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!viewer.Reading.IsCompleted && clock.ElapsedMilliseconds < 10_000)
            TestWait.Pump(10);
        return viewer;
    }

    // Picked, with the shader values open: once opened, the card follows the pick.
    private static void PickLeft(Views.ModelViewer viewer)
    {
        Assert.True(viewer.PickAt(new Vector3(.2f, .2f, 3), -Vector3.UnitZ));
        Assert.True(viewer.ShaderValuesOpen || viewer.OpenShaderValues());
    }

    private static void PickRight(Views.ModelViewer viewer)
    {
        Assert.True(viewer.PickAt(new Vector3(2.2f, .2f, 3), -Vector3.UnitZ));
        Assert.True(viewer.ShaderValuesOpen || viewer.OpenShaderValues());
    }

    // The bumpiness each triangle is drawn with: its material's uniform.
    private static (float Left, float Right) Drawn(Views.ModelViewer viewer)
    {
        viewer.FlushEdits();
        DrawableScene scene = viewer.Surfaces!;
        float At(float x) => scene.Materials[scene.Parts[(int)new PartVisibility(scene).PartAt(new Vector3(x, .2f, 3), -Vector3.UnitZ)!].Material].Gta().Uniforms[3];
        return (At(.2f), At(2.2f));
    }

    private static void Type(Views.ScrubField field, string value)
    {
        field.StartTyping();
        field.Editor!.Text = value;
        field.FinishTyping(keep: true);
    }

    [AvaloniaFact]
    public void A_shared_entry_offers_all_or_this_one_and_all_is_the_default()
    {
        Views.ModelViewer viewer = Open(Pair());
        PickLeft(viewer);
        Assert.Equal(2, viewer.Card.Shared);
        Assert.True(viewer.Card.ApplyToShown);
        Assert.False(viewer.Card.ApplyToOne);

        // All: both triangles change.
        Type(viewer.Card.Field("bumpiness")!, "2");
        Assert.Equal((2f, 2f), Drawn(viewer));
        Assert.Single(viewer.Surfaces!.Gta().Sources);
    }

    [AvaloniaFact]
    public void This_one_gives_the_picked_geometry_an_entry_of_its_own_at_its_first_change()
    {
        Views.ModelViewer viewer = Open(Pair());
        PickLeft(viewer);
        DrawableMaterial shared = viewer.Card.Material!;
        viewer.Card.ApplyToOne = true;
        Views.ScrubField field = viewer.Card.Field("bumpiness")!;

        // A drag: its first step makes the copy, and the rest of it goes on in the same field, on the copy.
        field.BeginDrag();
        field.Drag(30, fine: false, continuing: false);
        Assert.Same(field, viewer.Card.Field("bumpiness"));
        field.Drag(60, fine: false, continuing: true);
        float dragged = field.Value;
        Assert.Equal(2, viewer.Surfaces!.Gta().Sources.Count);
        Assert.NotSame(shared, viewer.Card.Material);
        Assert.Equal((dragged, 1f), Drawn(viewer));
        Assert.Equal(1f, ShaderEdits.Current(shared, "bumpiness")[0]);
        // The copy is the left's alone: no Apply to, and the right still shares nothing with it.
        Assert.False(viewer.Card.ApplyToShown);
        Assert.True(viewer.ShaderEdits.Dirty);
        PickRight(viewer);
        Assert.Same(shared, viewer.Card.Material);
        Assert.Equal(1, viewer.Card.Shared);

        // One Ctrl+Z takes back the drag and the copy: the left shares the entry again.
        Assert.True(viewer.Command('Z'));
        Assert.Single(viewer.Surfaces.Gta().Sources);
        Assert.Equal((1f, 1f), Drawn(viewer));
        Assert.False(viewer.ShaderEdits.Dirty);
        PickLeft(viewer);
        Assert.Equal(2, viewer.Card.Shared);
    }

    [AvaloniaFact]
    public void A_geometry_given_an_entry_of_its_own_is_saved_with_it()
    {
        byte[]? written = null;
        Views.ModelViewer viewer = Open(Pair(), new SaveTarget(bytes => written = bytes));
        PickRight(viewer);
        viewer.Card.ApplyToOne = true;
        Type(viewer.Card.Field("bumpiness")!, "3");
        Assert.True(viewer.Save());
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!viewer.Saving.IsCompleted && clock.ElapsedMilliseconds < 10_000)
            TestWait.Pump(10);
        Assert.True(viewer.Saving.Result, viewer.StatusText.Text);
        Assert.False(viewer.ShaderEdits.Dirty);

        // The file has two entries now, the right triangle drawn with the second, the left still with the first.
        Drawable drawable = FiveFury.Ydr.Ydr.Read(written!).Drawable;
        Assert.Equal(2, drawable.Materials.Count);
        Assert.Equal(1f, ShaderEdits.Current(drawable.Materials[0], "bumpiness")[0]);
        Assert.Equal(3f, ShaderEdits.Current(drawable.Materials[1], "bumpiness")[0]);
        var scene = GtaScene.Build(drawable, []);
        Assert.Equal((1f, 3f), (At(scene, .2f), At(scene, 2.2f)));

        static float At(DrawableScene scene, float x) =>
            scene.Materials[scene.Parts[(int)new PartVisibility(scene).PartAt(new Vector3(x, .2f, 3), -Vector3.UnitZ)!].Material].Gta().Uniforms[3];
    }

    [AvaloniaFact]
    public void A_number_typed_in_this_one_goes_to_its_geometry_when_another_is_picked()
    {
        Views.ModelViewer viewer = Open(Pair());
        PickLeft(viewer);
        viewer.Card.ApplyToOne = true;
        Views.ScrubField field = viewer.Card.Field("bumpiness")!;
        field.StartTyping();
        field.Editor!.Text = "3";
        // Picking the right ends the typing: the left gets an entry of its own with it, the right keeps the shared one.
        PickRight(viewer);
        Assert.Null(field.Editor);
        Assert.Equal((3f, 1f), Drawn(viewer));
        Assert.Equal(2, viewer.Surfaces!.Gta().Sources.Count);
        Assert.Equal(1f, viewer.Card.Field("bumpiness")!.Value);
    }

    [AvaloniaFact]
    public void Picking_the_paint_slot_shown_in_this_one_changes_nothing()
    {
        DrawableMaterial paint = new DrawableMaterialInput { Name = "surface", Shader = "vehicle_paint3" }.Build(GameTarget.Legacy);
        var edits = new ShaderEdits();
        var card = new Views.ShaderValuesCard(edits);
        int asked = 0;
        card.SplitRequested = () =>
        {
            asked++;
            return null;
        };
        card.Show("door", paint, geometries: 2);
        card.ApplyToOne = true;
        ShaderValue colour = card.Values.Single(value => value.Name == "matDiffuseColor");
        float[] now = ShaderEdits.Current(paint, "matDiffuseColor");
        card.PickSlot(colour, now[0] == 2 ? (int)now[1] : null);
        Assert.Equal(0, asked);
        Assert.False(edits.Dirty);
        // Another slot asks for the entry of its own, and with none given, nothing is changed.
        card.PickSlot(colour, now[0] == 2 && now[1] == 3 ? 4 : 3);
        Assert.Equal(1, asked);
        Assert.Equal(now, ShaderEdits.Current(paint, "matDiffuseColor"));
        Assert.False(edits.Dirty);
    }

    [AvaloniaFact]
    public void Textures_saved_while_a_split_is_unsaved_are_written_with_it()
    {
        Action<SavedDocument>? tell = null;
        byte[]? written = null;
        Views.ModelViewer viewer = Open(TexturedPair(4), new SaveTarget(bytes => written = bytes), textures => tell = textures.Saved);
        PickLeft(viewer);
        Assert.True(viewer.OpenTextures());
        // Saved in the texture editor, renamed, and a split made while the drawable is read again with them.
        byte[] saved = TexturedPair(8, "pair_x");
        tell!(new SavedDocument([.. ModelContent.EmbeddedTextures("pair.ydr", saved)], saved,
            new Dictionary<string, string> { ["pair_d"] = "pair_x" }));
        viewer.Card.ApplyToOne = true;
        Type(viewer.Card.Field("bumpiness")!, "3");
        Wait(viewer.TexturesSaved);
        // The split stays, drawn as it was; saved, it is written with the 8-pixel texture all the same.
        Assert.Equal(2, viewer.Surfaces!.Gta().Sources.Count);
        Assert.Equal((3f, 1f), Drawn(viewer));
        Assert.True(viewer.Save());
        Wait(viewer.Saving);
        Assert.True(viewer.Saving.Result, viewer.StatusText.Text);
        FiveFury.Ydr.Ydr file = FiveFury.Ydr.Ydr.Read(written!);
        Assert.Equal(2, file.Drawable.Materials.Count);
        HikariHopper.Textures.DictionaryTexture embedded = ModelContent.EmbeddedTextures("pair.ydr", written!).Single();
        Assert.Equal((8, "pair_x"), (embedded.Width, embedded.Name));
        // Both entries, the split's too, refer to it by its new name.
        Assert.All(file.Drawable.Materials, material =>
            Assert.Equal("pair_x", material.GetParameters().Single(value => value.Texture is not null).Texture!.Name));
    }

    [AvaloniaFact]
    public void A_save_while_the_drawable_is_read_again_with_saved_textures_writes_them()
    {
        Action<SavedDocument>? tell = null;
        byte[]? written = null;
        Views.ModelViewer viewer = Open(TexturedPair(4), new SaveTarget(bytes => written = bytes), textures => tell = textures.Saved);
        PickLeft(viewer);
        Type(viewer.Card.Field("bumpiness")!, "2");
        Assert.True(viewer.OpenTextures());
        byte[] saved = TexturedPair(8);
        tell!(new SavedDocument([.. ModelContent.EmbeddedTextures("pair.ydr", saved)], saved));

        // Ctrl+S before the drawable is read again with them: the textures are put in what is written, with the values.
        Assert.True(viewer.Command('S'));
        Wait(viewer.Saving);
        Assert.True(viewer.Saving.Result, viewer.StatusText.Text);
        Assert.Equal(8, ModelContent.EmbeddedTextures("pair.ydr", written!).Single().Width);
        Assert.Equal(2f, ShaderEdits.Current(FiveFury.Ydr.Ydr.Read(written!).Drawable.Materials[0], "bumpiness")[0]);
        Wait(viewer.TexturesSaved);
        Assert.Equal(("pair.ydr", false), (viewer.DocumentName, viewer.Dirty));
    }

    [AvaloniaFact]
    public void The_games_textures_read_before_a_save_dont_bring_back_the_drawable_from_before_it()
    {
        // The pair's texture is only in the game's dictionaries, whose tables come after it is shown; the read with
        // them is held while a geometry is given an entry of its own and saved.
        var builder = new DrawableBuilder { Name = "pair" };
        var material = new DrawableMaterialInput { Name = "surface", Shader = "normal_spec" };
        material.Textures["DiffuseSampler"] = new FiveFury.Textures.TextureReference("pair_d");
        builder.Materials.Add(material);
        foreach (float x in new[] { 0f, 2f })
        {
            var mesh = new DrawableMeshInput([new(x, 0, 0), new(x + 1, 0, 0), new(x, 1, 0)], [0, 1, 2], "surface");
            mesh.SetChannel(CommonFury.Vertices.VertexSemantic.TexCoord0, [new(0, 0, 0, 0), new(1, 0, 0, 0), new(0, 1, 0, 0)]);
            var model = new DrawableModelInput();
            model.Meshes.Add(mesh);
            builder.Models.Add(model);
        }
        byte[] ydr = new FiveFury.Ydr.Ydr(builder.Build(GameTarget.Legacy), GameTarget.Legacy).Write();
        var tables = new TaskCompletionSource<IReadOnlyList<NearbyDictionary>>();
        var viewer = new Views.ModelViewer(new ModelFile("pair.ydr", ydr) { GameDictionaries = tables.Task, SaveTarget = new SaveTarget(_ => { }) });
        Wait(viewer.Reading);
        Assert.Equal("1 texture not found", viewer.Location);

        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        byte[] dictionary = Textures.TextureTestKit.Bytes(Textures.TextureTestKit.Dictionary("pair_d"));
        tables.SetResult([new NearbyDictionary("pair_txd.ytd", dictionary.Length, () =>
        {
            entered.Set();
            release.Wait(10_000);
            return dictionary;
        })]);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!entered.IsSet && clock.ElapsedMilliseconds < 10_000)
            TestWait.Pump(10);
        Assert.True(entered.IsSet);

        PickLeft(viewer);
        viewer.Card.ApplyToOne = true;
        Type(viewer.Card.Field("bumpiness")!, "3");
        Assert.True(viewer.Save());
        Wait(viewer.Saving);
        Assert.True(viewer.Saving.Result, viewer.StatusText.Text);

        // The read from before the save finishes: it is read again from what was saved, the split kept.
        release.Set();
        Wait(viewer.GameTexturesAdded);
        Assert.Equal(2, viewer.Surfaces!.Gta().Sources.Count);
        Assert.Equal((3f, 1f), Drawn(viewer));
        Assert.Equal("", viewer.Location);
    }

    [AvaloniaFact]
    public void Textures_saved_before_the_games_come_are_shown_with_the_games_too()
    {
        // The pair has a texture of its own and one only in the game's dictionaries, whose tables come after it is shown.
        static byte[] Mixed(int size)
        {
            var builder = new DrawableBuilder { Name = "pair" };
            var material = new DrawableMaterialInput { Name = "surface", Shader = "normal_spec" };
            material.Textures["DiffuseSampler"] = new FiveFury.Textures.TextureReference(
                new FiveFury.Textures.Texture("pair_d", size, size, CommonFury.Textures.TextureFormat.BC1Unorm, 1, new byte[size * size / 2]));
            material.Textures["BumpSampler"] = new FiveFury.Textures.TextureReference("pair_n");
            builder.Materials.Add(material);
            var mesh = new DrawableMeshInput([new(0, 0, 0), new(1, 0, 0), new(0, 1, 0)], [0, 1, 2], "surface");
            mesh.SetChannel(CommonFury.Vertices.VertexSemantic.TexCoord0, [new(0, 0, 0, 0), new(1, 0, 0, 0), new(0, 1, 0, 0)]);
            var model = new DrawableModelInput();
            model.Meshes.Add(mesh);
            builder.Models.Add(model);
            return new FiveFury.Ydr.Ydr(builder.Build(GameTarget.Legacy), GameTarget.Legacy).Write();
        }
        var tables = new TaskCompletionSource<IReadOnlyList<NearbyDictionary>>();
        // The folder's other dictionary is looked in while a texture is missing: the read after the texture save is
        // held there until the game's textures are shown.
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        bool hold = false;
        byte[] other = Textures.TextureTestKit.Bytes(Textures.TextureTestKit.Dictionary("other_d"));
        Action<SavedDocument>? tell = null;
        var viewer = new Views.ModelViewer(new ModelFile("pair.ydr", Mixed(4))
        {
            GameDictionaries = tables.Task,
            OpenTextures = textures => tell = textures.Saved,
            Nearby = [new NearbyDictionary("other.ytd", other.Length, () =>
            {
                if (Volatile.Read(ref hold))
                {
                    entered.Set();
                    release.Wait(10_000);
                }
                return other;
            })],
        });
        Wait(viewer.Reading);
        Assert.Equal("1 texture not found", viewer.Location);

        Volatile.Write(ref hold, true);
        Assert.True(viewer.OpenTextures());
        byte[] saved = Mixed(8);
        tell!(new SavedDocument([.. ModelContent.EmbeddedTextures("pair.ydr", saved)], saved));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!entered.IsSet && clock.ElapsedMilliseconds < 10_000)
            TestWait.Pump(10);
        Assert.True(entered.IsSet);
        Volatile.Write(ref hold, false);

        // The game's come and are shown; then the read begun before them finishes, without them.
        byte[] game = Textures.TextureTestKit.Bytes(Textures.TextureTestKit.Dictionary("pair_n"));
        tables.SetResult([new NearbyDictionary("pair_txd.ytd", game.Length, () => game)]);
        Wait(viewer.GameTexturesAdded);
        Assert.Equal("", viewer.Location);
        release.Set();
        Wait(viewer.TexturesSaved);
        Assert.Equal("", viewer.Location);
        Assert.Equal(8, viewer.Surfaces!.Materials.Single().Gta().Diffuse!.Width);
    }

    [AvaloniaFact]
    public void Undo_takes_back_shader_values_and_embedded_textures_in_the_order_they_were_changed()
    {
        Action<SavedDocument>? tell = null;
        byte[]? written = null;
        Views.ModelViewer viewer = Open(TexturedPair(4), new SaveTarget(bytes => written = bytes), textures => tell = textures.Saved);
        int Width() => viewer.Surfaces!.Materials.First(material => material.Gta().Diffuse is not null).Gta().Diffuse!.Width;
        PickLeft(viewer);
        Type(viewer.Card.Field("bumpiness")!, "2");
        Assert.True(viewer.OpenTextures());
        byte[] saved = TexturedPair(8);
        tell!(new SavedDocument([.. ModelContent.EmbeddedTextures("pair.ydr", saved)], saved));
        Wait(viewer.TexturesSaved);
        Assert.Equal(8, Width());
        Assert.Equal((2f, 2f), Drawn(viewer));

        // Ctrl+Z takes the textures back first, then the value: then nothing is left to save.
        Assert.True(viewer.Command('Z'));
        Wait(viewer.TexturesSaved);
        Assert.Equal(4, Width());
        Assert.Equal((2f, 2f), Drawn(viewer));
        Assert.True(viewer.HasUnsavedChanges);
        Assert.True(viewer.Command('Z'));
        Assert.Equal((1f, 1f), Drawn(viewer));
        Assert.False(viewer.HasUnsavedChanges);
        Assert.Equal(("pair.ydr", false), (viewer.DocumentName, viewer.Dirty));

        // Ctrl+Y does both again, and Ctrl+S writes both.
        Assert.True(viewer.Command('Y'));
        Assert.True(viewer.Command('Y'));
        Wait(viewer.TexturesSaved);
        Assert.Equal(8, Width());
        Assert.Equal((2f, 2f), Drawn(viewer));
        Assert.True(viewer.Command('S'));
        Wait(viewer.Saving);
        Assert.True(viewer.Saving.Result, viewer.StatusText.Text);
        Assert.Equal(8, ModelContent.EmbeddedTextures("pair.ydr", written!).Single().Width);
        Assert.Equal(2f, ShaderEdits.Current(FiveFury.Ydr.Ydr.Read(written!).Drawable.Materials[0], "bumpiness")[0]);

        // Undone once saved, the textures are a change again: the file has the 8-pixel ones.
        Assert.True(viewer.Command('Z'));
        Wait(viewer.TexturesSaved);
        Assert.Equal(4, Width());
        Assert.True(viewer.HasUnsavedChanges);
    }

    [AvaloniaFact]
    public void A_texture_change_made_while_a_split_is_unsaved_shows_once_the_split_is_saved()
    {
        Action<SavedDocument>? tell = null;
        byte[]? written = null;
        Views.ModelViewer viewer = Open(TexturedPair(4), new SaveTarget(bytes => written = bytes), textures => tell = textures.Saved);
        int Width() => viewer.Surfaces!.Materials.First(material => material.Gta().Diffuse is not null).Gta().Diffuse!.Width;
        // The left triangle given an entry of its own, not saved; then 8-pixel textures from the editor.
        PickLeft(viewer);
        viewer.Card.ApplyToOne = true;
        Type(viewer.Card.Field("bumpiness")!, "3");
        Assert.True(viewer.OpenTextures());
        tell!(new SavedDocument([.. ModelContent.EmbeddedTextures("pair.ydr", TexturedPair(8))], TexturedPair(8)));
        Wait(viewer.TexturesSaved);
        // Held back while the split isn't in the file, the drawable shows them once it's saved.
        Assert.Equal(4, Width());
        Assert.True(viewer.Save());
        Wait(viewer.Saving);
        Assert.True(viewer.Saving.Result, viewer.StatusText.Text);
        Wait(viewer.TexturesSaved);
        Assert.Equal(8, Width());
        Assert.Equal(8, ModelContent.EmbeddedTextures("pair.ydr", written!).Single().Width);
    }

    [AvaloniaFact]
    public void Undoing_texture_changes_keeps_a_split_saved_between_them()
    {
        Action<SavedDocument>? tell = null;
        byte[]? written = null;
        Views.ModelViewer viewer = Open(TexturedPair(4), new SaveTarget(bytes => written = bytes), textures => tell = textures.Saved);
        int Width() => viewer.Surfaces!.Materials.First(material => material.Gta().Diffuse is not null).Gta().Diffuse!.Width;
        void Textures(byte[] saved)
        {
            Assert.True(viewer.OpenTextures());
            tell!(new SavedDocument([.. ModelContent.EmbeddedTextures("pair.ydr", saved)], saved));
            Wait(viewer.TexturesSaved);
        }
        void Save()
        {
            Assert.True(viewer.Save());
            Wait(viewer.Saving);
            Assert.True(viewer.Saving.Result, viewer.StatusText.Text);
        }
        // 8-pixel textures; then the left triangle given an entry of its own, and saved.
        Textures(TexturedPair(8));
        PickLeft(viewer);
        viewer.Card.ApplyToOne = true;
        Type(viewer.Card.Field("bumpiness")!, "3");
        Save();
        Assert.Equal(2, FiveFury.Ydr.Ydr.Read(written!).Drawable.Materials.Count);
        // 16-pixel textures over the saved drawable, as the editor would give them.
        FiveFury.Ydr.Ydr bigger = FiveFury.Ydr.Ydr.Read(written!);
        GtaModelFormat.PutEmbedded([bigger.Drawable], [.. ModelContent.EmbeddedTextures("pair.ydr", TexturedPair(16))]);
        Textures(bigger.Write());
        Assert.Equal(16, Width());

        // Both texture changes undone: the 4-pixel textures, on the drawable as saved, its split kept.
        Assert.True(viewer.Command('Z'));
        Wait(viewer.TexturesSaved);
        Assert.Equal(8, Width());
        Assert.True(viewer.Command('Z'));
        Wait(viewer.TexturesSaved);
        Assert.Equal(4, Width());
        Assert.Equal(2, viewer.Surfaces!.Gta().Sources.Count);
        Assert.Equal((3f, 1f), Drawn(viewer));
        Save();
        FiveFury.Ydr.Ydr file = FiveFury.Ydr.Ydr.Read(written!);
        Assert.Equal(2, file.Drawable.Materials.Count);
        Assert.Equal(4, ModelContent.EmbeddedTextures("pair.ydr", written!).Single().Width);
    }

    [AvaloniaFact]
    public void Once_saved_as_another_file_its_embedded_textures_still_open_as_the_viewer_has_them()
    {
        using var folder = new Textures.TempFolder();
        var opened = new List<EmbeddedTextures>();
        Views.ModelViewer viewer = Open(TexturedPair(4), textures: textures => opened.Add(textures));
        var window = new Avalonia.Controls.Window { Width = 900, Height = 600, Content = viewer };
        window.Show();
        TestWait.Pump(50);
        void PressT()
        {
            viewer.Focus();
            Avalonia.Headless.HeadlessWindowExtensions.KeyPress(window, Avalonia.Input.Key.T, Avalonia.Input.RawInputModifiers.None,
                Avalonia.Input.PhysicalKey.T, "t");
        }
        Assert.True(viewer.Parts.TexturesRow.IsVisible);
        PressT();
        Assert.Single(opened);
        viewer.Dialogs = new Textures.FakeDialogs { SaveFile = folder.File("copy.ydr") };
        Task<bool> saving = viewer.SaveAs();
        Wait(saving);
        Assert.True(saving.Result, viewer.StatusText.Text);

        // The texture editor opens what the viewer has, which is what the copy holds.
        PressT();
        Assert.Equal(2, opened.Count);
        Assert.True(viewer.Parts.TexturesRow.IsVisible);
        Assert.Equal(File.ReadAllBytes(folder.File("copy.ydr")), opened[1].Data);
        window.Close();
    }

    [AvaloniaFact]
    public void A_geometry_split_by_bone_says_what_else_it_is_drawn_on()
    {
        // A fragment's skinned body: one geometry, drawn as the chassis, the door and the extra.
        DrawableScene scene = FragmentViewerTests.DamagedScene();
        Assert.Same(scene.Gta().Geometries[0], scene.Gta().Geometries[1]);
        Assert.Equal(["chassis", "extra_1"], Views.ModelViewer.AlsoDrawnOn(scene, 1));
        var card = new Views.ShaderValuesCard(new ShaderEdits());
        card.SetAlsoOn(Views.ModelViewer.AlsoDrawnOn(scene, 1));
        Assert.Equal("Also drawn on chassis and extra_1", card.AlsoOn);
        card.SetAlsoOn(["a", "b", "c", "d"]);
        Assert.Equal("Also drawn on a, b and 2 more", card.AlsoOn);
        card.SetAlsoOn([]);
        Assert.Equal("", card.AlsoOn);
    }

    [Fact]
    public void A_split_is_undone_with_the_first_change_made_in_it()
    {
        Drawable drawable = FiveFury.Ydr.Ydr.Read(Pair()).Drawable;
        List<DrawableMaterial> list = drawable.Materials;
        DrawableMaterial material = list[0];
        DrawableGeometry geometry = drawable.Lods[DrawableLod.High].Models[0].Geometries[0];
        var edits = new ShaderEdits();
        int rebuilt = 0;
        edits.StructureChanged += () => rebuilt++;
        DrawableMaterial copy = edits.Split(geometry, list, material);
        Assert.Equal((2, (ushort)1), (list.Count, geometry.MaterialIndex));
        Assert.True(edits.Dirty);
        edits.Set(copy, "bumpiness", [4, 0, 0, 0]);
        edits.Close();
        Assert.True(edits.Undo());
        Assert.Equal((1, (ushort)0), (list.Count, geometry.MaterialIndex));
        Assert.Equal(1, rebuilt);
        Assert.False(edits.Dirty);
        Assert.False(edits.Undo());
    }

    [Fact]
    public void A_split_after_a_change_can_still_be_reset_to_what_the_file_has()
    {
        Drawable drawable = FiveFury.Ydr.Ydr.Read(Pair()).Drawable;
        List<DrawableMaterial> list = drawable.Materials;
        DrawableMaterial material = list[0];
        float[] file = ShaderEdits.Current(material, "bumpiness");
        var edits = new ShaderEdits();
        edits.Set(material, "bumpiness", [4, 0, 0, 0]);
        edits.Close();
        DrawableMaterial copy = edits.Split(drawable.Lods[DrawableLod.High].Models[0].Geometries[0], list, material);
        Assert.True(edits.IsChanged(copy, "bumpiness"));
        edits.Set(copy, "bumpiness", [5, 0, 0, 0]);
        edits.Close();

        // Undone and done again, it still knows.
        Assert.True(edits.Undo());
        Assert.True(edits.Redo());
        Assert.Equal(file, edits.Original(copy, "bumpiness"));
        edits.Reset(copy, "bumpiness");

        Assert.Equal(file, ShaderEdits.Current(copy, "bumpiness"));
        Assert.False(edits.IsChanged(copy, "bumpiness"));
        Assert.True(edits.IsChanged(material, "bumpiness"));
    }

    [Fact]
    public void Another_geometry_split_in_place_of_a_saved_one_is_a_change()
    {
        Drawable drawable = FiveFury.Ydr.Ydr.Read(Pair()).Drawable;
        List<DrawableMaterial> list = drawable.Materials;
        DrawableMaterial material = list[0];
        DrawableGeometry left = drawable.Lods[DrawableLod.High].Models[0].Geometries[0];
        DrawableGeometry right = drawable.Lods[DrawableLod.High].Models[1].Geometries[0];
        var edits = new ShaderEdits();
        edits.Set(edits.Split(left, list, material), "bumpiness", [4, 0, 0, 0]);
        edits.MarkSaved();
        Assert.False(edits.Dirty);
        // The left's split undone and the right's made, its value put back: as many splits, but not the file's.
        Assert.True(edits.Undo());
        DrawableMaterial copy = edits.Split(right, list, material);
        edits.Set(copy, "bumpiness", [4, 0, 0, 0]);
        edits.Reset(copy, "bumpiness");
        Assert.True(edits.HasUnsavedSplits);
        Assert.True(edits.Dirty);
    }
}
