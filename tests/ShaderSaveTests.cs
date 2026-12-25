using System.Numerics;
using Avalonia.Headless.XUnit;
using FiveFury.Drawables;
using FiveFury.Rpf;
using HikariHopper.Core;
using HikariHopper.Tests.Textures;
using HikariHopper.Rendering;
using HikariHopper.ViewModels;

namespace HikariHopper.Tests;

public sealed class ShaderSaveTests
{
    private static Views.ModelViewer Open(byte[] ydr, SaveTarget? target)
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

    // The triangle's bumpiness, typed on the card.
    private static void Bump(Views.ModelViewer viewer, string value)
    {
        Views.ScrubField field = viewer.Card.Field("bumpiness")!;
        field.StartTyping();
        field.Editor!.Text = value;
        field.FinishTyping(keep: true);
        viewer.FlushEdits();
    }

    private static float BumpinessOf(byte[] ydr) =>
        ShaderEdits.Current(FiveFury.Ydr.Ydr.Read(ydr).Drawable.Materials[0], "bumpiness")[0];

    [AvaloniaFact]
    public void Ctrl_S_writes_the_file_again_with_the_values_changed()
    {
        byte[]? written = null;
        var finished = new List<bool>();
        bool prepared = false;
        Views.ModelViewer viewer = Open(ShaderValuesTests.Triangle(),
            new SaveTarget(bytes => written = bytes, () => prepared = true, finished.Add));
        // Nothing changed, nothing to save.
        Assert.False(viewer.Command('S'));
        Assert.Equal("tri.ydr", viewer.TitleText.Text);

        Bump(viewer, "2.5");
        Assert.Equal("tri.ydr *", viewer.TitleText.Text);
        Assert.True(viewer.Command('S'));
        Wait(viewer.Saving);
        Assert.True(viewer.Saving.Result);
        Assert.True(prepared);
        Assert.Equal([true], finished);
        // The file as written has the new value, and is the file's now: no reset, no asterisk.
        Assert.Equal(2.5f, BumpinessOf(written!));
        Assert.False(viewer.ShaderEdits.Dirty);
        Assert.False(viewer.Card.ResetShown("bumpiness"));
        Assert.Equal("tri.ydr", viewer.TitleText.Text);
        Assert.Equal("Saved tri.ydr", viewer.StatusText.Text);
        viewer.Close();
    }

    [AvaloniaFact]
    public void A_save_that_fails_says_why_and_keeps_the_changes()
    {
        var finished = new List<bool>();
        Views.ModelViewer viewer = Open(ShaderValuesTests.Triangle(),
            new SaveTarget(_ => throw new IOException("The file is in use."), Finished: finished.Add));
        Bump(viewer, "3");
        Assert.True(viewer.Save());
        Wait(viewer.Saving);
        Assert.False(viewer.Saving.Result);
        Assert.Equal([false], finished);
        Assert.Equal("Couldn't save tri.ydr: The file is in use.", viewer.StatusText.Text);
        Assert.True(viewer.ShaderEdits.Dirty);
        Assert.Equal("tri.ydr *", viewer.TitleText.Text);
    }

    [AvaloniaFact]
    public void A_model_that_cant_be_written_says_why_and_keeps_the_changes()
    {
        // As the game libraries refuse one with something in it they can't write back.
        var refused = new CommonFury.ValidationException(new CommonFury.ValidationReport(
            [new CommonFury.Diagnostic("YDR001", "Its skeleton can't be written.", "Skeleton")]));
        Views.ModelViewer viewer = Open(ShaderValuesTests.Triangle(), new SaveTarget(_ => { }, () => throw refused));
        Bump(viewer, "3");
        viewer.Save();
        Assert.StartsWith("Couldn't save tri.ydr: ", viewer.StatusText.Text);
        Assert.Contains("Its skeleton can't be written.", viewer.StatusText.Text);
        Assert.True(viewer.ShaderEdits.Dirty);
    }

    [AvaloniaFact]
    public void A_value_changed_while_saving_before_the_app_closes_is_not_counted_saved()
    {
        byte[]? written = null;
        using var gate = new ManualResetEventSlim();
        Views.ModelViewer viewer = Open(ShaderValuesTests.Triangle(), new SaveTarget(bytes =>
        {
            Assert.True(gate.Wait(TimeSpan.FromSeconds(10)));
            written = bytes;
        }));
        Bump(viewer, "2");
        Task<bool> saved = viewer.SaveBeforeClosing();
        // Changed again while the first value is written: the file has the first, and the second is still unsaved.
        Bump(viewer, "4");
        gate.Set();
        Wait(saved);
        Assert.False(saved.Result);
        Assert.Equal(2f, BumpinessOf(written!));
        Assert.True(viewer.ShaderEdits.Dirty);
        Assert.True(viewer.HasUnsavedChanges);

        // Saved with nothing changed meanwhile, it is.
        written = null;
        Task<bool> again = viewer.SaveBeforeClosing();
        Wait(again);
        Assert.True(again.Result);
        Assert.Equal(4f, BumpinessOf(written!));
        Assert.False(viewer.ShaderEdits.Dirty);
    }

    [AvaloniaFact]
    public void Closing_with_unsaved_values_asks_first()
    {
        byte[]? written = null;
        Views.ModelViewer viewer = Open(ShaderValuesTests.Triangle(), new SaveTarget(bytes => written = bytes));
        Bump(viewer, "2");

        // Asked: Cancel stays open, with the change.
        viewer.Close();
        Views.TextureUnsavedChangesDialog dialog = viewer.UnsavedDialog!;
        Assert.Equal("Save changes to tri.ydr?", dialog.QuestionText.Text);
        Assert.False(viewer.Viewport.IsVisible);
        dialog.CancelButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Assert.Null(viewer.UnsavedDialog);
        Assert.True(viewer.ShaderEdits.Dirty);

        // Asked again: Save writes it, then closes.
        viewer.Close();
        viewer.UnsavedDialog!.SaveButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Wait(viewer.Saving);
        TestWait.Pump(20);
        Assert.Equal(2, BumpinessOf(written!));
        Assert.Null(viewer.UnsavedDialog);
    }

    [AvaloniaFact]
    public void Closing_while_a_save_is_written_waits_for_it()
    {
        using var written = new ManualResetEventSlim();
        Views.ModelViewer viewer = Open(ShaderValuesTests.Triangle(), new SaveTarget(_ => written.Wait()));
        Bump(viewer, "2");
        Assert.True(viewer.Save());
        viewer.Close();
        Assert.Null(viewer.UnsavedDialog);
        Assert.False(viewer.Closing);
        // Once written there is nothing left to save: it closes without asking.
        written.Set();
        Wait(viewer.Saving);
        TestWait.Pump(20);
        Assert.Null(viewer.UnsavedDialog);
        Assert.True(viewer.Closing);
    }

    [AvaloniaFact]
    public void A_change_undone_while_a_save_is_written_is_asked_about_once_it_is()
    {
        using var written = new ManualResetEventSlim();
        Views.ModelViewer viewer = Open(ShaderValuesTests.Triangle(), new SaveTarget(_ => written.Wait()));
        Bump(viewer, "2");
        Assert.True(viewer.Save());
        // The file gets 2 and the viewer is back at 1, which only the finished save makes a change.
        Assert.True(viewer.ShaderEdits.Undo());
        viewer.Close();
        Assert.Null(viewer.UnsavedDialog);
        written.Set();
        Wait(viewer.Saving);
        TestWait.Pump(20);
        Assert.NotNull(viewer.UnsavedDialog);
        Assert.False(viewer.Closing);
    }

    [AvaloniaFact]
    public void Save_and_close_asks_again_for_a_change_made_while_it_was_written()
    {
        using var written = new ManualResetEventSlim();
        Views.ModelViewer viewer = Open(ShaderValuesTests.Triangle(), new SaveTarget(_ => written.Wait()));
        Bump(viewer, "2");
        viewer.Close();
        viewer.UnsavedDialog!.SaveButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Bump(viewer, "3");
        written.Set();
        Wait(viewer.Saving);
        TestWait.Pump(20);
        Assert.False(viewer.Closing);
        Assert.NotNull(viewer.UnsavedDialog);
        Assert.True(viewer.ShaderEdits.Dirty);
    }

    [AvaloniaFact]
    public void Dont_save_closes_without_writing()
    {
        bool written = false;
        Views.ModelViewer viewer = Open(ShaderValuesTests.Triangle(), new SaveTarget(_ => written = true));
        Bump(viewer, "2");
        viewer.Close();
        viewer.UnsavedDialog!.DiscardButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Assert.Null(viewer.UnsavedDialog);
        Assert.False(written);
    }

    [AvaloniaFact]
    public void A_file_with_nowhere_to_save_closes_without_asking()
    {
        Views.ModelViewer viewer = Open(ShaderValuesTests.Triangle(), target: null);
        Bump(viewer, "2");
        Assert.False(viewer.Save());
        viewer.Close();
        Assert.Null(viewer.UnsavedDialog);
    }

    [AvaloniaFact]
    public void A_drawable_in_an_rpf_is_saved_back_into_it()
    {
        using var folder = new TempFolder();
        string archivePath = folder.File("props.rpf");
        var archive = new RpfArchive("props.rpf");
        Rpf7Writer.AddStandalone(archive, "tri.ydr", ShaderValuesTests.Triangle());
        Rpf7Writer.AddStandalone(archive, "keep.txt", "untouched"u8.ToArray());
        archive.Save(archivePath);
        Rpf7ArchiveNode source = Rpf7ArchiveNode.OpenRoot(archivePath, null);
        var target = new ArchiveEntryTarget(archivePath, "tri.ydr", null, source);
        byte[] data = ((RpfResourceFileEntry)source.Archive.Find("tri.ydr")!).ReadStandalone();
        Views.ModelViewer viewer = Open(data, new SaveTarget(target.Save, target.Prepare));
        Bump(viewer, "1.75");
        Assert.True(viewer.Save());
        Wait(viewer.Saving);
        Assert.True(viewer.Saving.Result, viewer.StatusText.Text);
        Rpf7ArchiveNode saved = Rpf7ArchiveNode.OpenRoot(archivePath, null);
        try
        {
            Assert.Equal("untouched"u8.ToArray(), ((RpfBinaryFileEntry)saved.Archive.Find("keep.txt")!).ReadStandalone());
            Assert.Equal(1.75f, BumpinessOf(((RpfResourceFileEntry)saved.Archive.Find("tri.ydr")!).ReadStandalone()));
        }
        finally
        {
            saved.Close();
        }
    }

    [Fact]
    public void Edits_to_one_rpf_wait_for_each_other()
    {
        using var folder = new TempFolder();
        string archivePath = folder.File("props.rpf");
        var archive = new RpfArchive("props.rpf");
        Rpf7Writer.AddStandalone(archive, "tri.ydr", ShaderValuesTests.Triangle());
        archive.Save(archivePath);
        byte[] model = ShaderValuesTests.Triangle("default");
        Task? save = null;
        // A model save asked for while an explorer change is being made waits for it, and keeps it.
        Rpf7Writer.Mutate(archivePath, null, "", edited =>
        {
            save = Task.Run(() => Rpf7Writer.ReplaceEntry(archivePath, null, "tri.ydr", model));
            Assert.False(save.Wait(300));
            Rpf7Writer.AddStandalone(edited, "added.txt", "added"u8.ToArray());
        });
        Assert.True(save!.Wait(10_000));
        Rpf7ArchiveNode saved = Rpf7ArchiveNode.OpenRoot(archivePath, null);
        try
        {
            Assert.Equal("added"u8.ToArray(), ((RpfBinaryFileEntry)saved.Archive.Find("added.txt")!).ReadStandalone());
            byte[] written = ((RpfResourceFileEntry)saved.Archive.Find("tri.ydr")!).ReadStandalone();
            Assert.Equal(FiveFury.Ydr.Ydr.Read(model).Drawable.Materials[0].ShaderHash, FiveFury.Ydr.Ydr.Read(written).Drawable.Materials[0].ShaderHash);
        }
        finally
        {
            saved.Close();
        }
    }
}

[Collection(ExplorerCollection.Name)]
public sealed class SaveTargetTests : ExplorerTestBase
{
    [AvaloniaFact]
    public void A_loose_drawable_opened_from_the_explorer_is_saved_over_its_file()
    {
        MakeGame();
        string path = Path.Combine(Work, "tri.ydr");
        File.WriteAllBytes(path, ShaderValuesTests.Triangle());
        var bridge = new ExplorerViewModel();
        bridge.OpenGame(Work);
        Settle(bridge);
        ModelFile? opened = null;
        bridge.ModelFileOpened += (_, file) => opened = file;
        bridge.ActivateEntry(Enumerable.Range(0, bridge.EntriesModel.Count).Single(row => bridge.EntriesModel[row].Name == "tri.ydr"));

        SaveTarget target = opened!.SaveTarget!;
        target.Prepare?.Invoke();
        target.Write([1, 2, 3, 4]);
        target.Finished?.Invoke(true);
        Assert.Equal([(byte)1, 2, 3, 4], File.ReadAllBytes(path));
        Assert.Equal("Saved tri.ydr", bridge.Status);
    }

    [AvaloniaFact]
    public void A_drawables_embedded_textures_open_as_the_viewer_has_them_and_each_change_goes_into_it_not_its_rpf()
    {
        static byte[] Textured(int size) => TestDrawables.Triangle(diffuse: new FiveFury.Textures.Texture("tri_d", size, size,
            CommonFury.Textures.TextureFormat.BC1Unorm, 1, new byte[size * size / 2]));
        MakeGame();
        string archivePath = Path.Combine(Work, "props.rpf");
        var archive = new RpfArchive("props.rpf");
        Rpf7Writer.AddStandalone(archive, "tri.ydr", Textured(4));
        archive.Save(archivePath);
        var bridge = new ExplorerViewModel();
        bridge.OpenGame(Work);
        Settle(bridge);
        bridge.ActivateEntry(RowFor(bridge, "props.rpf"));
        Settle(bridge);
        Assert.True(bridge.InArchive);
        ModelFile? opened = null;
        bridge.ModelFileOpened += (_, file) => opened = file;
        bridge.ActivateEntry(RowFor(bridge, "tri.ydr"));
        Assert.NotNull(opened);
        byte[] before = File.ReadAllBytes(archivePath);

        // T opens the drawable the viewer has (here with an 8-pixel texture), not the RPF's.
        SavedDocument? told = null;
        opened.OpenTextures!(new EmbeddedTextures("tri.ydr", Textured(8), null, saved => told = saved));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while ((bridge.TextureViewer.Loading || bridge.TextureViewer.TextureCount == 0) && clock.ElapsedMilliseconds < 10_000)
            TestWait.Pump(10);
        Assert.DoesNotContain("Could not open", bridge.Status);
        Assert.Equal("tri.ydr", bridge.TextureViewer.SourceName);
        Assert.Equal("8 × 8", Assert.Single(bridge.TextureViewer.TexturesModel).Dimensions);

        // A change goes into the viewer as it is made, with nothing saved in the editor: closing it has nothing to ask.
        // The RPF is left as it was; the viewer is what saves it.
        Assert.True(bridge.TextureViewer.SavesEachChange);
        Assert.True(bridge.TextureViewer.RenameSelected("tri_x"));
        clock.Restart();
        while ((told is null || bridge.TextureViewer.Modified) && clock.ElapsedMilliseconds < 10_000)
            TestWait.Pump(10);
        Assert.NotNull(told);
        Assert.Equal("tri_x", Assert.Single(told.Textures).Name);
        Assert.Equal("tri_x", Rendering.ModelContent.EmbeddedTextures("tri.ydr", told.Data).Single().Name);
        Assert.False(bridge.TextureViewer.Modified);
        Assert.Equal(before, File.ReadAllBytes(archivePath));

        // Undone in the editor, that goes into the viewer too.
        told = null;
        Assert.True(bridge.TextureViewer.Undo());
        clock.Restart();
        while ((told is null || bridge.TextureViewer.Modified) && clock.ElapsedMilliseconds < 10_000)
            TestWait.Pump(10);
        Assert.Equal("tri_d", Assert.Single(told!.Textures).Name);
        Assert.False(bridge.TextureViewer.Modified);
    }
}
