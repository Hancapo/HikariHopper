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
    internal static void Bump(Views.ModelViewer viewer, string value)
    {
        Hikari.ScrubField field = viewer.Card.Field("bumpiness")!;
        field.StartTyping();
        field.Editor!.Text = value;
        field.FinishTyping(keep: true);
        viewer.FlushEdits();
    }

    internal static float BumpinessOf(byte[] ydr) =>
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
        Assert.Equal(("tri.ydr", false), (viewer.DocumentName, viewer.Dirty));

        Bump(viewer, "2.5");
        Assert.Equal(("tri.ydr", true), (viewer.DocumentName, viewer.Dirty));
        Assert.True(viewer.Command('S'));
        Wait(viewer.Saving);
        Assert.True(viewer.Saving.Result);
        Assert.True(prepared);
        Assert.Equal([true], finished);
        // The file as written has the new value, and is the file's now: no reset, not modified.
        Assert.Equal(2.5f, BumpinessOf(written!));
        Assert.False(viewer.ShaderEdits.Dirty);
        Assert.False(viewer.Card.ResetShown("bumpiness"));
        Assert.Equal(("tri.ydr", false), (viewer.DocumentName, viewer.Dirty));
        Assert.Equal("Saved tri.ydr", viewer.StatusText.Text);
        viewer.Discard();
    }

    [AvaloniaFact]
    public void What_an_exporter_left_in_a_file_doesnt_stop_it_being_saved()
    {
        // Bytes after the model that nothing refers to, and a triangle too many.
        FiveFury.Ydr.Ydr made = FiveFury.Ydr.Ydr.Read(ShaderValuesTests.Triangle());
        var source = FiveFury.Resources.ResourceFile.Read(made.Write());
        byte[] system = source.SystemData.ToArray();
        system.AsSpan(^16..).Fill(0x42);
        int count = system.AsSpan().IndexOf((ReadOnlySpan<byte>)[3, 0, 0, 0, 1, 0, 0, 0]);
        Assert.True(count > 0);
        system[count + 4] = 2;
        byte[] ydr = FiveFury.Resources.ResourceFile.Create(source.Header.Version, system, source.GraphicsData, source.Header.SystemFlags, source.Header.GraphicsFlags).Write();
        FiveFury.Ydr.Ydr broken = FiveFury.Ydr.Ydr.Read(ydr);
        Assert.Equal(2u, broken.Drawable.Geometries.Single().PrimitiveCount);
        Assert.Throws<CommonFury.ValidationException>(() => broken.Write());

        byte[]? written = null;
        Views.ModelViewer viewer = Open(ydr, new SaveTarget(bytes => written = bytes));
        Assert.False(viewer.Dirty);
        Bump(viewer, "2.5");
        Assert.True(viewer.Command('S'));
        Wait(viewer.Saving);
        Assert.True(viewer.Saving.Result);
        Assert.Equal(2.5f, BumpinessOf(written!));
        Assert.True(FiveFury.Ydr.Ydr.Read(written!).Validate().IsValid);
        viewer.Discard();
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
        Assert.Equal(("tri.ydr", true), (viewer.DocumentName, viewer.Dirty));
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
}
