using System.Numerics;
using Avalonia.Headless.XUnit;
using FiveFury;
using CommonFury.Vertices;
using FiveFury.Drawables;
using FiveFury.Textures;
using HikariHopper.Rendering;
using HikariHopper.Tests.Textures;
using HikariHopper.ViewModels;

namespace HikariHopper.Tests;

public sealed class ViewerMenuTests
{
    // A triangle drawn with one shader entry, carrying a texture of its own, as a .ydr.
    private static byte[] Textured()
    {
        var mesh = new DrawableMeshInput([new(0, 0, 0), new(1, 0, 0), new(0, 1, 0)], [0, 1, 2], "surface");
        mesh.SetChannel(VertexSemantic.TexCoord0, [new(0, 0, 0, 0), new(1, 0, 0, 0), new(0, 1, 0, 0)]);
        var builder = new DrawableBuilder { Name = "tri" };
        var material = new DrawableMaterialInput { Name = "surface", Shader = "normal_spec" };
        material.Textures["DiffuseSampler"] = new TextureReference(TextureTestKit.Red("paint"));
        builder.Materials.Add(material);
        var model = new DrawableModelInput();
        model.Meshes.Add(mesh);
        builder.Models.Add(model);
        return new FiveFury.Ydr.Ydr(builder.Build(GameTarget.Legacy), GameTarget.Legacy).Write();
    }

    private static Views.ModelViewer Open(byte[] ydr, SaveTarget? target = null)
    {
        var viewer = new Views.ModelViewer(new ModelFile("tri.ydr", ydr) { SaveTarget = target });
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!viewer.Reading.IsCompleted && clock.ElapsedMilliseconds < 10_000)
            TestWait.Pump(10);
        viewer.PickAt(new Vector3(.2f, .2f, 3), -Vector3.UnitZ);
        Assert.True(viewer.OpenShaderValues());
        return viewer;
    }

    private static void Wait(Task task)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!task.IsCompleted && clock.ElapsedMilliseconds < 10_000)
            TestWait.Pump(10);
        Assert.True(task.IsCompleted);
    }

    private static void Bump(Views.ModelViewer viewer, string value)
    {
        Views.ScrubField field = viewer.Card.Field("bumpiness")!;
        field.StartTyping();
        field.Editor!.Text = value;
        field.FinishTyping(keep: true);
        viewer.FlushEdits();
    }

    private static bool Enabled(Views.Controls.ViewerMenuRow menus, string title, string text) =>
        menus.ItemsOf(title).Single(item => item.Text == text).Enabled;

    [AvaloniaFact]
    public void The_3d_viewer_has_file_and_edit_menus_whose_items_say_when_they_can_be_used()
    {
        Views.ModelViewer viewer = Open(Textured(), new SaveTarget(_ => { }));
        Views.Controls.ViewerMenuRow menus = viewer.Menus;
        Assert.Equal(["File", "Edit"], menus.Titles);
        Assert.Equal(["Save", "Save as…", "-", "Embedded textures…", "Extract all textures…"],
            menus.ItemsOf("File").Select(item => item.Text));
        Assert.Equal(["Undo", "Redo", "-", "Reset the picked shader's values", "Reset every shader value"],
            menus.ItemsOf("Edit").Select(item => item.Text));
        Assert.Equal("Ctrl+Shift+S", menus.ItemsOf("File").Single(item => item.Text == "Save as…").Shortcut);

        // Nothing changed: Save, Undo, Redo and the resets can't be used; Save as and Extract can.
        Assert.False(Enabled(menus, "File", "Save"));
        Assert.True(Enabled(menus, "File", "Save as…"));
        Assert.True(Enabled(menus, "File", "Extract all textures…"));
        Assert.False(Enabled(menus, "Edit", "Undo"));
        Assert.False(Enabled(menus, "Edit", "Reset every shader value"));

        Bump(viewer, "2");
        Assert.True(Enabled(menus, "File", "Save"));
        Assert.True(Enabled(menus, "Edit", "Undo"));
        Assert.True(Enabled(menus, "Edit", "Reset the picked shader's values"));
        Assert.True(menus.Run("Edit", "Undo"));
        Assert.Equal(1, ShaderEdits.Current(viewer.Card.Material!, "bumpiness")[0]);
        Assert.True(Enabled(menus, "Edit", "Redo"));
        Assert.True(menus.Run("Edit", "Redo"));
        Assert.Equal(2, ShaderEdits.Current(viewer.Card.Material!, "bumpiness")[0]);
        Assert.True(menus.Run("Edit", "Reset every shader value"));
        Assert.False(viewer.ShaderEdits.Dirty);
        Assert.False(menus.Run("File", "Save"));
    }

    [AvaloniaFact]
    public void Ctrl_y_and_ctrl_shift_z_redo_and_ctrl_w_closes()
    {
        Views.ModelViewer viewer = Open(Textured());
        Bump(viewer, "3");
        Assert.True(viewer.Command('Z'));
        Assert.True(viewer.Command('Y'));
        Assert.Equal(3, ShaderEdits.Current(viewer.Card.Material!, "bumpiness")[0]);
        Assert.True(viewer.Command('Z'));
        Assert.True(viewer.Command('Z', shift: true));
        Assert.Equal(3, ShaderEdits.Current(viewer.Card.Material!, "bumpiness")[0]);
        // A new change forgets what was undone.
        viewer.Command('Z');
        Bump(viewer, "4");
        Assert.False(viewer.Command('Y'));
        // Closing is the window's, by its tab.
        Assert.False(viewer.Command('W'));
    }

    [AvaloniaFact]
    public void Save_as_writes_the_drawable_as_it_is_to_a_file_which_save_then_saves_to()
    {
        using var folder = new TempFolder();
        Views.ModelViewer viewer = Open(Textured());
        var dialogs = new FakeDialogs { SaveFile = folder.File("copy") };
        viewer.Dialogs = dialogs;
        Bump(viewer, "2.5");

        // Picked without its extension: it gets the file's.
        Task<bool> saving = viewer.SaveAs();
        Wait(saving);
        Assert.True(saving.Result, viewer.StatusText.Text);
        string copy = folder.File("copy.ydr");
        Assert.Equal(2.5f, ShaderEdits.Current(FiveFury.Ydr.Ydr.Read(File.ReadAllBytes(copy)).Drawable.Materials[0], "bumpiness")[0]);
        Assert.Equal("Save tri.ydr as", Assert.Single(dialogs.Titles));
        Assert.Equal(("copy.ydr", false), (viewer.DocumentName, viewer.Dirty));
        Assert.False(viewer.ShaderEdits.Dirty);

        // From now on Save saves there.
        Bump(viewer, "3");
        Assert.Equal(("copy.ydr", true), (viewer.DocumentName, viewer.Dirty));
        Assert.True(viewer.Save());
        Wait(viewer.Saving);
        Assert.Equal(3f, ShaderEdits.Current(FiveFury.Ydr.Ydr.Read(File.ReadAllBytes(copy)).Drawable.Materials[0], "bumpiness")[0]);
        // Its embedded textures are the file it was opened as's, which it no longer is.
        Assert.False(Enabled(viewer.Menus, "File", "Embedded textures…"));
    }

    [AvaloniaFact]
    public void Save_as_keeps_another_extension_and_never_replaces_a_file_that_wasnt_picked()
    {
        using var folder = new TempFolder();
        string beside = folder.File("tri.ydr");
        File.WriteAllBytes(beside, [1, 2, 3]);
        Views.ModelViewer viewer = Open(Textured());

        // Typed with another extension: the file's is added after it, and the drawable beside it is left alone.
        viewer.Dialogs = new FakeDialogs { SaveFile = folder.File("tri.backup") };
        Task<bool> saving = viewer.SaveAs();
        Wait(saving);
        Assert.True(saving.Result, viewer.StatusText.Text);
        Assert.True(File.Exists(folder.File("tri.backup.ydr")));
        Assert.Equal([(byte)1, 2, 3], File.ReadAllBytes(beside));
        Assert.Equal(("tri.backup.ydr", false), (viewer.DocumentName, viewer.Dirty));

        // Typed without one, a file of the name it gets is there, which the dialog didn't ask about replacing.
        viewer.Dialogs = new FakeDialogs { SaveFile = folder.File("tri") };
        saving = viewer.SaveAs();
        Wait(saving);
        Assert.False(saving.Result);
        Assert.Equal([(byte)1, 2, 3], File.ReadAllBytes(beside));
        Assert.Contains("already there", viewer.StatusText.Text);

        // Picked itself, it is replaced.
        viewer.Dialogs = new FakeDialogs { SaveFile = beside };
        saving = viewer.SaveAs();
        Wait(saving);
        Assert.True(saving.Result, viewer.StatusText.Text);
        Assert.NotEqual([(byte)1, 2, 3], File.ReadAllBytes(beside));
    }

    [AvaloniaFact]
    public void Extract_all_textures_writes_every_texture_the_drawable_is_drawn_with_as_dds_files()
    {
        using var folder = new TempFolder();
        // Its diffuse map of its own, and a normal map found in the dictionary beside it.
        var mesh = new DrawableMeshInput([new(0, 0, 0), new(1, 0, 0), new(0, 1, 0)], [0, 1, 2], "surface");
        mesh.SetChannel(VertexSemantic.TexCoord0, [new(0, 0, 0, 0), new(1, 0, 0, 0), new(0, 1, 0, 0)]);
        var material = new DrawableMaterialInput { Name = "surface", Shader = "normal" };
        material.Textures["DiffuseSampler"] = new TextureReference(TextureTestKit.Red("paint"));
        material.Textures["BumpSampler"] = new TextureReference("wall_n");
        var builder = new DrawableBuilder { Name = "tri" };
        builder.Materials.Add(material);
        // And a shader entry of its own that none of its geometry uses, with a map of its own.
        var spare = new DrawableMaterialInput { Name = "spare", Shader = "default" };
        spare.Textures["DiffuseSampler"] = new TextureReference(TextureTestKit.Red("spare"));
        builder.Materials.Add(spare);
        var model = new DrawableModelInput();
        model.Meshes.Add(mesh);
        builder.Models.Add(model);
        byte[] ydr = new FiveFury.Ydr.Ydr(builder.Build(GameTarget.Legacy), GameTarget.Legacy).Write();
        var beside = new TextureDictionary();
        beside.Textures.Add(TextureTestKit.Red("wall_n"));
        beside.Textures.Add(TextureTestKit.Red("unused"));
        var viewer = new Views.ModelViewer(new ModelFile("tri.ydr", ydr) { Dictionaries = [new FiveFury.Ytd.Ytd(beside, GameTarget.Legacy).Write()] });
        Wait(viewer.Reading);
        viewer.Dialogs = new FakeDialogs { Folder = folder.Path };
        Task<bool> extracting = viewer.ExtractTextures();
        Wait(extracting);
        Assert.True(extracting.Result, viewer.StatusText.Text);
        // Both it is drawn with, and not the one beside it nor the spare entry's, which it doesn't draw with.
        Assert.Equal(["paint.dds", "wall_n.dds"], Directory.GetFiles(folder.Path).Select(Path.GetFileName).Order());
        Assert.Equal("Extracted 2 textures", viewer.StatusText.Text);

        // A drawable drawn without textures has none to extract.
        Views.ModelViewer bare = Open(ShaderValuesTests.Triangle());
        Assert.False(Enabled(bare.Menus, "File", "Extract all textures…"));
    }

    [Fact]
    public void A_split_geometry_is_redone_with_its_change()
    {
        Drawable drawable = FiveFury.Ydr.Ydr.Read(ShaderValuesTests.Triangle()).Drawable;
        List<DrawableMaterial> list = drawable.Materials;
        DrawableGeometry geometry = drawable.Lods[CommonFury.Assets.DrawableLod.High].Models[0].Geometries[0];
        var edits = new ShaderEdits();
        int rebuilt = 0;
        edits.StructureChanged += () => rebuilt++;
        DrawableMaterial copy = edits.Split(geometry, list, list[0]);
        edits.Set(copy, "bumpiness", [4, 0, 0, 0]);
        edits.Close();
        edits.Undo();
        Assert.Single(list);
        Assert.True(edits.Redo());
        Assert.Equal(2, list.Count);
        Assert.Equal((ushort)1, geometry.MaterialIndex);
        Assert.Equal(4, ShaderEdits.Current(copy, "bumpiness")[0]);
        Assert.True(edits.Dirty);
        Assert.Equal(2, rebuilt);
    }

    [AvaloniaFact]
    public void A_collision_or_a_navmesh_has_only_what_applies_to_it_in_the_menus()
    {
        // No shader values to edit, undo or save, and no textures: File, with Save as and Close.
        byte[] box = new FiveFury.Ybn.Ybn(new FiveFury.Bounds.BoundBox(new CommonFury.Numerics.Aabb3(new Vector3(-1), new Vector3(1)))).Write();
        foreach (var file in new[] { new ModelFile("box.ybn", box), new ModelFile("navmesh[0][0].ynv", [1, 2, 3]) })
        {
            var viewer = new Views.ModelViewer(file);
            Assert.Equal(["File"], viewer.Menus.Titles);
            Assert.Equal([("Save as…", "Ctrl+Shift+S", true)], viewer.Menus.ItemsOf("File"));
        }
        // A drawable keeps both, whatever it has to offer now.
        var drawable = new Views.ModelViewer(new ModelFile("tri.ydr", Textured()));
        Assert.Equal(["File", "Edit"], drawable.Menus.Titles);
    }

    [AvaloniaFact]
    public void Save_as_writes_a_collision_as_it_was_opened_and_never_replaces_a_file_that_wasnt_picked()
    {
        using var folder = new TempFolder();
        byte[] box = new FiveFury.Ybn.Ybn(new FiveFury.Bounds.BoundBox(new CommonFury.Numerics.Aabb3(new Vector3(-1), new Vector3(1)))).Write();
        var viewer = new Views.ModelViewer(new ModelFile("box.ybn", box));
        var dialogs = new FakeDialogs { SaveFile = folder.File("copy") };
        viewer.Dialogs = dialogs;
        // Picked without its extension, from Ctrl+Shift+S: it gets the file's, and the bytes it was opened with.
        Assert.True(viewer.Command('s', shift: true));
        Wait(viewer.Saving);
        Assert.Equal(box, File.ReadAllBytes(folder.File("copy.ybn")));
        Assert.Equal("Save box.ybn as", Assert.Single(dialogs.Titles));
        Assert.Equal(("copy.ybn", false), (viewer.DocumentName, viewer.Dirty));
        Assert.Equal("Saved copy.ybn", viewer.StatusText.Text);
        // A file of the name with the extension added, which wasn't the one picked, isn't replaced.
        File.WriteAllBytes(folder.File("other.ybn"), [9]);
        dialogs.SaveFile = folder.File("other");
        Task<bool> again = viewer.SaveAs();
        Wait(again);
        Assert.False(again.Result);
        Assert.Equal([9], File.ReadAllBytes(folder.File("other.ybn")));
    }

    [AvaloniaFact]
    public void The_text_viewer_has_file_and_edit_menus()
    {
        var viewer = new Views.TextViewer(HikariHopper.Core.TextDocument.Load("notes.txt", "one\ntwo\n"u8.ToArray()));
        Assert.Equal(["File", "Edit"], viewer.Menus.Titles);
        Assert.Equal(["Save", "Save as…", "-", "Close"], viewer.Menus.ItemsOf("File").Select(item => item.Text));
        Assert.Equal(["Undo", "Redo", "-", "Cut", "Copy", "Paste", "Select all", "-", "Find…", "Find next", "Find previous"],
            viewer.Menus.ItemsOf("Edit").Select(item => item.Text));
        // Find next needs something to find.
        Assert.False(Enabled(viewer.Menus, "Edit", "Find next"));
        viewer.FindField.Text = "two";
        Assert.True(Enabled(viewer.Menus, "Edit", "Find next"));
    }
}
