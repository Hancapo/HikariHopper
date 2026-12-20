using HikariHopper.Textures;
using HikariHopper.ViewModels;
using static HikariHopper.Tests.Textures.TextureTestKit;

namespace HikariHopper.Tests.Textures;

/// <summary>Port of the texture side of test_document_lifecycle.py.</summary>
public sealed class DocumentLifecycleTests
{
    private static (TextureViewerViewModel Viewer, string Path) EditedDocument(TempFolder folder, FakeDialogs? dialogs = null)
    {
        string path = folder.File("first.ytd");
        File.WriteAllBytes(path, Bytes(Dictionary("paint")));
        TextureViewerViewModel viewer = Viewer(dialogs: dialogs);
        viewer.OpenDictionary("first.ytd", path, File.ReadAllBytes(path));
        Settle(viewer);
        Assert.True(viewer.RenameSelected("edited"));
        return (viewer, path);
    }

    private static IReadOnlyList<string> SavedNames(string path) => YtdSaving.Read(File.ReadAllBytes(path)).Names;

    [AvaloniaFact]
    public void A_change_that_fails_to_go_into_the_viewer_is_tried_once_until_the_next_change()
    {
        int tries = 0;
        TextureViewerViewModel viewer = Viewer();
        viewer.OpenDictionary("tri.ytd", "", Bytes(Dictionary("paint")),
            sourceSaver: _ => { tries++; throw new IOException("the viewer is gone"); }, afterSave: _ => { }, savesEachChange: true);
        Settle(viewer);

        // It stops at its error, the change kept, rather than try again and again.
        Assert.True(viewer.RenameSelected("tuned"));
        Settle(viewer);
        Settle(viewer);
        Assert.Equal(1, tries);
        Assert.True(viewer.Modified);
        Assert.True(viewer.TexturesModel[0].Modified);
        Assert.False(viewer.OperationBusy);
        Assert.Contains("Could not save tri.ytd", viewer.Status);

        // Another change is tried once more.
        Assert.True(viewer.RenameSelected("tuned again"));
        Settle(viewer);
        Settle(viewer);
        Assert.Equal(2, tries);
    }

    [AvaloniaFact]
    public void Undone_back_to_a_change_whose_save_failed_it_is_tried_again()
    {
        int tries = 0;
        bool refuse = true;
        TextureViewerViewModel viewer = Viewer();
        viewer.OpenDictionary("tri.ytd", "", Bytes(Dictionary("paint")), sourceSaver: _ =>
        {
            tries++;
            if (refuse)
                throw new IOException("the viewer is busy");
        }, afterSave: _ => { }, savesEachChange: true);
        Settle(viewer);
        Assert.True(viewer.RenameSelected("tuned"));
        Settle(viewer);
        Assert.Equal(1, tries);

        // The next change saves; undone back to the one that failed, that is tried again, and goes in.
        refuse = false;
        Assert.True(viewer.RenameSelected("retuned"));
        Settle(viewer);
        Assert.Equal(2, tries);
        Assert.True(viewer.Undo());
        Settle(viewer);
        Assert.Equal(3, tries);
        Assert.False(viewer.Modified);
        Assert.False(viewer.TexturesModel[0].Modified);
    }

    [AvaloniaFact]
    public void Saved_as_a_file_of_its_own_the_viewers_textures_wait_for_a_save()
    {
        using var folder = new TempFolder();
        string copy = folder.File("copy.ytd");
        int saves = 0, told = 0;
        TextureViewerViewModel viewer = Viewer(dialogs: new FakeDialogs { SaveFile = copy });
        viewer.OpenDictionary("tri.ytd", "", Bytes(Dictionary("paint")), sourceSaver: _ => saves++, afterSave: _ => told++,
            savesEachChange: true);
        Settle(viewer);
        Assert.True(viewer.RenameSelected("tuned"));
        Settle(viewer);
        Assert.Equal((1, 1), (saves, told));

        Assert.True(viewer.SaveYtdAs().GetAwaiter().GetResult());
        Settle(viewer);
        Assert.Equal("copy.ytd", viewer.SourceName);
        Assert.False(viewer.SavesEachChange);
        byte[] written = File.ReadAllBytes(copy);

        // A change after it, an undo too, is the file's, waiting for a save: neither the file nor the viewer gets it.
        Assert.True(viewer.RenameSelected("retuned"));
        Settle(viewer);
        Assert.True(viewer.Undo());
        Assert.True(viewer.Undo());
        Settle(viewer);
        Assert.True(viewer.Modified);
        Assert.Equal(written, File.ReadAllBytes(copy));
        Assert.Equal((1, 1), (saves, told));
    }

    [AvaloniaTheory]
    [InlineData("cancel")]
    [InlineData("discard")]
    [InlineData("save")]
    public async Task OpeningAnotherYtdRequiresADecision(string decision)
    {
        using var folder = new TempFolder();
        var (viewer, path) = EditedDocument(folder);
        int prompts = 0, opens = 0;
        viewer.UnsavedChangesRequested += (_, _) => prompts++;
        viewer.OpenRequested += (_, _) => opens++;
        viewer.OpenDictionary("second.ytd", "", Bytes(Dictionary("other")));
        Assert.Equal(1, prompts);
        Assert.Equal("first.ytd", viewer.SourceName);
        Assert.True(viewer.Modified);
        await viewer.ResolvePendingChanges(decision);
        Settle(viewer);
        Assert.Equal(decision == "cancel" ? "first.ytd" : "second.ytd", viewer.SourceName);
        Assert.Equal(decision == "cancel" ? 0 : 1, opens);
        Assert.Equal(decision == "save" ? ["edited"] : ["paint"], SavedNames(path));
        if (decision == "cancel")
        {
            Assert.True(viewer.Modified);
            Assert.True(viewer.CanUndo);
        }
        Assert.Null(viewer.PendingChange);
    }

    [AvaloniaFact]
    public void EachSaveTellsWhoOpenedTheDocumentWhatItWrote()
    {
        using var folder = new TempFolder();
        string path = folder.File("first.ytd");
        File.WriteAllBytes(path, Bytes(Dictionary("paint")));
        TextureViewerViewModel viewer = Viewer();
        var told = new List<SavedDocument>();
        viewer.OpenDictionary("first.ytd", path, File.ReadAllBytes(path), afterSave: told.Add);
        Settle(viewer);

        // Saved twice, still open: told each time, what it wrote then.
        Assert.True(viewer.RenameSelected("edited"));
        Assert.True(viewer.SaveYtd());
        Settle(viewer);
        SavedDocument first = Assert.Single(told);
        Assert.Equal(["edited"], first.Textures.Select(texture => texture.Name));
        Assert.True(viewer.RenameSelected("again"));
        Assert.True(viewer.SaveYtd());
        Settle(viewer);
        Assert.Equal(2, told.Count);
        Assert.Equal(["again"], told[1].Textures.Select(texture => texture.Name));
        Assert.Equal(File.ReadAllBytes(path), told[1].Data);
        // Closing tells nothing more.
        viewer.CloseDocument();
        Assert.Equal(2, told.Count);

        // Closed without saving: nothing to tell.
        viewer.OpenDictionary("first.ytd", path, File.ReadAllBytes(path), afterSave: told.Add);
        Settle(viewer);
        viewer.CloseDocument();
        Assert.Equal(2, told.Count);

        // Replaced by another: the next document's saves aren't told to whoever opened the first.
        viewer.OpenDictionary("first.ytd", path, File.ReadAllBytes(path), afterSave: told.Add);
        Settle(viewer);
        Assert.True(viewer.RenameSelected("third"));
        Assert.True(viewer.SaveYtd());
        Settle(viewer);
        Assert.Equal(3, told.Count);
        Assert.Equal(["third"], told[2].Textures.Select(texture => texture.Name));
        string second = folder.File("second.ytd");
        File.WriteAllBytes(second, Bytes(Dictionary("other")));
        viewer.OpenDictionary("second.ytd", second, File.ReadAllBytes(second));
        Settle(viewer);
        Assert.True(viewer.RenameSelected("fourth"));
        Assert.True(viewer.SaveYtd());
        Settle(viewer);
        Assert.Equal(3, told.Count);
    }

    [AvaloniaFact]
    public async Task RequestCloseClearsTheDocumentAfterDiscard()
    {
        using var folder = new TempFolder();
        var (viewer, _) = EditedDocument(folder);
        int closed = 0;
        viewer.CloseRequested += (_, _) => closed++;
        viewer.RequestClose();
        Assert.Equal(0, closed);
        await viewer.ResolvePendingChanges("discard");
        Settle(viewer);
        Assert.Equal(1, closed);
        Assert.Equal(0, viewer.TextureCount);
        Assert.False(viewer.Modified);
        Assert.False(viewer.HasDocument);
        Assert.Equal("No texture dictionary loaded", viewer.Status);
    }

    [AvaloniaFact]
    public async Task FailedSaveCancelsDocumentSwitch()
    {
        using var folder = new TempFolder();
        var (viewer, _) = EditedDocument(folder);
        viewer.WriteFile = (_, _) => throw new IOException("simulated write failure");
        var results = new List<bool>();
        viewer.SaveFinished += (_, success) => results.Add(success);
        viewer.OpenDictionary("second.ytd", "", Bytes(Dictionary("other")));
        await viewer.ResolvePendingChanges("save");
        Settle(viewer);
        Assert.Equal("first.ytd", viewer.SourceName);
        Assert.True(viewer.Modified);
        Assert.Equal("Could not save first.ytd: simulated write failure", viewer.Status);
        Assert.Null(viewer.PendingChange);
        Assert.Equal([false], results);
    }

    [AvaloniaFact]
    public async Task CancelledSaveAsPreservesDocument()
    {
        using var folder = new TempFolder();
        var dialogs = new FakeDialogs { SaveFile = null };
        var (viewer, _) = EditedDocument(folder, dialogs);
        viewer.SetSourceForTesting("first.ytd", "");
        viewer.OpenDictionary("second.ytd", "", Bytes(Dictionary("other")));
        await viewer.ResolvePendingChanges("save");
        Assert.Equal(["Save texture dictionary"], dialogs.Titles);
        Assert.Equal("first.ytd", viewer.SourceName);
        Assert.True(viewer.Modified);
        Assert.Null(viewer.PendingChange);
    }

    [AvaloniaFact]
    public void DocumentChangeWaitsForAnInFlightSave()
    {
        using var folder = new TempFolder();
        var (viewer, _) = EditedDocument(folder);
        using var release = new ManualResetEventSlim();
        Assert.True(viewer.StartSave("first.ytd", () => release.Wait(5000)));
        int ran = 0;
        try
        {
            viewer.RequestDocumentChange(() => ran++);
            Assert.True(viewer.Saving);
            Assert.Equal(0, ran);
        }
        finally
        {
            release.Set();
        }
        Settle(viewer);
        Assert.Equal(1, ran);
        Assert.False(viewer.Saving);
    }

    [AvaloniaFact]
    public void BusyOperationsBlockDocumentChanges()
    {
        TextureViewerViewModel viewer = Loaded(Dictionary("paint"));
        using var release = new ManualResetEventSlim();
        Assert.True(viewer.StartTransform("Resizing", texture => { release.Wait(5000); return texture; }));
        int ran = 0;
        viewer.RequestDocumentChange(() => ran++);
        Assert.Equal("Wait for the texture operation to finish", viewer.Status);
        release.Set();
        Settle(viewer);
        Assert.Equal(0, ran);
        viewer.RequestDocumentChange(() => ran++);
        Assert.Equal(1, ran);
    }

    [AvaloniaFact]
    public void ReadFailureReportsTheError()
    {
        TextureViewerViewModel viewer = Viewer();
        int opens = 0;
        viewer.OpenRequested += (_, _) => opens++;
        viewer.OpenDictionary("broken.ytd", "", [1, 2, 3]);
        Assert.True(viewer.Loading);
        Assert.Equal("Reading texture dictionary…", viewer.Status);
        Settle(viewer);
        Assert.Equal(1, opens);
        Assert.False(viewer.Loading);
        Assert.False(viewer.HasDocument);
        Assert.NotEqual("", viewer.Error);
        Assert.Equal($"Could not read texture dictionary: {viewer.Error}", viewer.Status);
    }
}
