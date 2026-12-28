using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using HikariHopper.Core;
using HikariHopper.Textures;
using HikariHopper.ViewModels;
using HikariHopper.Views;
using HikariHopper.Views.Controls;
using Kit = HikariHopper.Tests.Textures.TextureTestKit;

namespace HikariHopper.Tests;

/// <summary>Texture dictionaries in tabs of their own: the temporary one, those kept, and the way back to the folder.</summary>
[Collection(ExplorerCollection.Name)]
public sealed class FileTabTests : ExplorerTestBase
{
    private readonly MainWindow window = new() { Width = 1200, Height = 760 };
    private readonly ExplorerSession session = new();

    private ExplorerTabsViewModel Tabs => session.Tabs;

    private ExplorerViewModel Active => Tabs.ActiveBridge;

    private ExplorerViewModel Open()
    {
        MakeGame();
        foreach (string name in new[] { "a.ytd", "b.ytd", "c.ytd" })
            File.WriteAllBytes(Path.Combine(Work, name), Kit.Bytes(Kit.Dictionary("paint_" + name[0])));
        var archive = new FiveFury.Rpf.RpfArchive("cars.rpf");
        archive.AddResource("vehicles/adder.ytd", Kit.Bytes(Kit.Dictionary("adder_body")));
        archive.AddResource("vehicles/zentorno.ytd", Kit.Bytes(Kit.Dictionary("zentorno_body")));
        archive.Save(Path.Combine(Work, "cars.rpf"));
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
        Kit.Settle(Active.TextureViewer);
        TestWait.Pump(30);
    }

    // The tabs in order: the active one marked ">", the temporary "~", one with unsaved changes "*".
    private string Strip() => string.Join(' ', Tabs.Tabs.Select(tab =>
        (tab == Active ? ">" : "") + tab.TabTitle + (tab.IsTemporary ? "~" : "") + (tab.FileModified ? "*" : "")));

    private void Edit()
    {
        Assert.True(Active.TextureViewer.RenameSelected("tuned"));
        Loaded();
    }

    private void Press(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        window.KeyReleaseQwerty(key, modifiers);
        Loaded();
    }

    private TextureEditor Editor => Assert.IsType<TextureEditor>(Page);

    private Control? Page => ((ExplorerScreen)window.ExplorerScreenHost.Content!).Page;

    [AvaloniaFact]
    public void AFileOnlyLookedAtGivesItsTabToTheNext()
    {
        ExplorerViewModel folder = Open();
        Activate(folder, "a.ytd");
        Assert.Equal("Home >a.ytd~", Strip());
        Assert.Equal("paint_a", Active.TextureViewer.SelectedName);
        Assert.False(ModalOverlay.IsOpen(window));
        Assert.True(Editor.InTab);

        Tabs.ActivateTab(0);
        Activate(folder, "b.ytd");
        Assert.Equal("Home >b.ytd~", Strip());
        Assert.Equal("paint_b", Active.TextureViewer.SelectedName);
    }

    [AvaloniaFact]
    public void EditingOrKeepingATabLeavesItForTheNextFile()
    {
        ExplorerViewModel folder = Open();
        Activate(folder, "a.ytd");
        Edit();
        Assert.Equal("Home >a.ytd*", Strip());
        Active.OpenFolderFile("b.ytd");
        Loaded();
        Assert.Equal("Home a.ytd* >b.ytd~", Strip());
        Tabs.KeepTab(2);
        Tabs.ActivateTab(0);
        Activate(folder, "c.ytd");
        Assert.Equal("Home a.ytd* b.ytd >c.ytd~", Strip());
        // What was edited is as it was left.
        Assert.Equal("tuned", Tabs.Tabs[1].TextureViewer.SelectedName);
    }

    [AvaloniaFact]
    public void AFileOpenAlreadyIsShownWhereItIs()
    {
        ExplorerViewModel folder = Open();
        Activate(folder, "a.ytd");
        Edit();
        Active.OpenFolderFile("b.ytd");
        Loaded();
        Tabs.ActivateTab(0);
        Activate(folder, "a.ytd");
        Assert.Equal("Home >a.ytd* b.ytd~", Strip());
        Assert.Equal("tuned", Active.TextureViewer.SelectedName);
    }

    [AvaloniaFact]
    public void TheKeysStepThroughTheFolderAndGoBackToIt()
    {
        Activate(Open(), "a.ytd");
        Press(PhysicalKey.PageDown);
        Assert.Equal("Home >b.ytd~", Strip());
        Press(PhysicalKey.PageUp);
        Press(PhysicalKey.PageUp);
        Assert.Equal("Home >c.ytd~", Strip());
        // Escape goes back and leaves the file open.
        Press(PhysicalKey.Escape);
        Assert.Equal(">Home c.ytd~", Strip());
        Assert.IsType<WorkspaceView>(Page);
    }

    [AvaloniaFact]
    public void TheFolderKeysLeaveItsFilesAloneOnAFilesTab()
    {
        ExplorerViewModel folder = Open();
        Activate(folder, "a.ytd");
        Assert.False(Active.FilesShown);
        Assert.False(Active.HasWorld);
        // Delete is the texture's here, and F2 its name: never the file's.
        Press(PhysicalKey.Delete);
        Assert.NotNull(Editor.ToolDialog);
        Press(PhysicalKey.Escape);
        TestWait.Pump(50);
        Assert.Equal("Home >a.ytd~", Strip());
        Assert.True(File.Exists(Path.Combine(Work, "a.ytd")));
    }

    [AvaloniaFact]
    public void ClosingAFileGoesBackToTheFolderItCameFrom()
    {
        ExplorerViewModel folder = Open();
        Tabs.NewTab();
        Tabs.ActivateTab(0);
        Activate(folder, "a.ytd");
        Assert.Equal("Home >a.ytd~ New tab", Strip());
        Press(PhysicalKey.W, RawInputModifiers.Control);
        TestWait.Until(() => Tabs.Tabs.Count == 2, "the tab closed");
        Assert.Equal(">Home New tab", Strip());

        // Reopened, it is the file again, kept.
        Press(PhysicalKey.T, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.Equal("Home >a.ytd New tab", Strip());
        Assert.Equal("paint_a", Active.TextureViewer.SelectedName);
    }

    [AvaloniaFact]
    public void OnlyClosingAnEditedFileAsks()
    {
        ExplorerViewModel folder = Open();
        Activate(folder, "a.ytd");
        Edit();
        Press(PhysicalKey.Escape);
        Activate(folder, "b.ytd");
        Assert.Null(session.UnsavedPrompt);
        Tabs.CloseTab(1);
        TestWait.Until(() => session.UnsavedPrompt is { IsOpen: true }, "the prompt about the edited file");
        Assert.Equal(3, Tabs.Tabs.Count);
        session.UnsavedPrompt!.Close();
        TestWait.Until(() => session.UnsavedPrompt is null, "the prompt gone");
        Assert.Equal("Home a.ytd* >b.ytd~", Strip());
    }

    [AvaloniaFact]
    public void TheLastFileClosedLeavesTheStartPage()
    {
        Activate(Open(), "a.ytd");
        Tabs.CloseTab(0);
        TestWait.Until(() => Tabs.Tabs.Count == 1, "the folder's tab closed");
        Assert.Equal(">a.ytd~", Strip());
        Tabs.CloseTab(0);
        TestWait.Until(() => !Active.IsFileTab, "the file's tab closed");
        Assert.Equal(">New tab", Strip());
        Assert.IsType<StartPage>(Page);
    }

    [AvaloniaFact]
    public void WithItsFolderClosedTheWayBackOpensIt()
    {
        ExplorerViewModel folder = Open();
        folder.GoToAddress("cars.rpf\\vehicles");
        Activate(folder, "adder.ytd");
        Tabs.CloseTab(0);
        TestWait.Until(() => Tabs.Tabs.Count == 1, "the folder's tab closed");
        Press(PhysicalKey.Escape);
        Assert.Equal(">vehicles adder.ytd~", Strip());
        Assert.Equal("cars.rpf\\vehicles", Active.AddressText);
    }

    [AvaloniaFact]
    public void TwoFilesOfAnArchiveAreSavedFromTheirTabs()
    {
        ExplorerViewModel folder = Open();
        folder.GoToAddress("cars.rpf\\vehicles");
        Activate(folder, "adder.ytd");
        Edit();
        Active.OpenFolderFile("zentorno.ytd");
        Loaded();
        Edit();
        Assert.Equal("vehicles adder.ytd* >zentorno.ytd*", Strip());
        for (int tab = 1; tab < 3; tab++)
        {
            Tabs.ActivateTab(tab);
            Press(PhysicalKey.S, RawInputModifiers.Control);
            TestWait.Until(() => !Active.EntryOperationBusy && !Active.FileModified, "the save");
        }
        Assert.Equal("vehicles adder.ytd >zentorno.ytd", Strip());
        // Both read back from the archive, each with its own change.
        foreach (string name in new[] { "adder.ytd", "zentorno.ytd" })
        {
            var tab = new ExplorerViewModel();
            tab.OpenGame(Work);
            Assert.True(tab.GoToAddress("cars.rpf\\vehicles"));
            Assert.Equal(["tuned"], YtdSaving.Read(tab.Provider.ReadEntryBytes(tab.EntriesModel[RowFor(tab, name)].Record)).Names);
            tab.Provider.Close();
        }
    }

    [AvaloniaFact]
    public void ThePathGoesToItsFolders()
    {
        ExplorerViewModel folder = Open();
        folder.GoToAddress("cars.rpf\\vehicles");
        Activate(folder, "adder.ytd");
        Assert.Equal(["cars.rpf", "vehicles", "adder.ytd"], Editor.Toolbar.PathSegments.Select(segment => segment.Label));
        Active.ShowFolder(Active.FolderAddress(1));
        Assert.Equal(">cars.rpf adder.ytd~", Strip());
        Tabs.ActivateTab(1);
        Active.ShowFolder(Active.FolderAddress(0));
        Assert.Equal(">Home adder.ytd~", Strip());
    }

    [AvaloniaFact]
    public void AFileThatCantBeReadOpensNoTabAndSaysWhy()
    {
        ExplorerViewModel folder = Open();
        int row = RowFor(folder, "a.ytd");
        File.Delete(Path.Combine(Work, "a.ytd"));
        folder.ActivateEntry(row);
        Assert.Equal(">Home", Strip());
        Assert.NotEqual("", folder.Status);
        Assert.Contains("a.ytd", folder.Status);
    }

    [AvaloniaFact]
    public void TheListBesideTheTexturesShowsAnotherFileWithAClick()
    {
        Activate(Open(), "a.ytd");
        // Not there until it is asked for.
        Assert.Null(Editor.FolderList);
        ChromeToolButton button = Editor.Rail.FolderButton;
        Assert.True(button.IsVisible);
        Assert.False(button.Sunken);
        button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        TestWait.Until(() => Editor.FolderHandle.IsVisible, "the list to slide open");
        // The button stays, raised, to hide it again.
        Assert.True(button.IsVisible);
        Assert.True(button.Sunken);
        window.CaptureRenderedFrame()?.Dispose();
        FolderFileList list = Editor.FolderList!;
        Assert.Equal(["a.ytd", "b.ytd", "c.ytd"], list.Rows.Select(row => row.Item!.Name));
        Assert.Equal("a.ytd", Assert.Single(list.Rows, row => row.IsCurrent).Item!.Name);
        Click(list.Rows[1]);
        Assert.Equal("Home >b.ytd~", Strip());
        Assert.Equal("b.ytd", Assert.Single(Editor.FolderList!.Rows, row => row.IsCurrent).Item!.Name);
        // The second click of a double-click keeps it.
        Click(Editor.FolderList!.Rows[1]);
        Assert.Equal("Home >b.ytd", Strip());

        // Hidden, it is hidden for every file, until it is asked back.
        Active.SetFoldersVisible(false);
        Assert.Null(Editor.FolderList);
        Active.StepFolderFile(1);
        Loaded();
        Assert.Equal("Home b.ytd >c.ytd~", Strip());
        Assert.Null(Editor.FolderList);
        Active.SetFoldersVisible(true);
        Assert.NotNull(Editor.FolderList);
        Assert.True(Tabs.Tabs[0].FoldersVisible);
    }

    [AvaloniaFact]
    public void ALongNameIsCutInTheMiddle()
    {
        MakeGame();
        foreach (string end in new[] { "kitchen", "bedroom" })
            File.WriteAllBytes(Path.Combine(Work, $"brofx_mansion_18_interior_furniture_{end}.ytd"), Kit.Bytes(Kit.Dictionary("paint")));
        session.Attach(window);
        window.Show();
        Active.OpenGame(Work);
        Settle(Active);
        Activate(Active, "brofx_mansion_18_interior_furniture_kitchen.ytd");
        Active.SetFoldersVisible(true);
        window.CaptureRenderedFrame()?.Dispose();
        // What the label draws, rather than its text: the runs of its one line.
        static string Drawn(Visual row) => string.Concat(row.GetVisualDescendants().OfType<TextBlock>().First(text => text.Text!.StartsWith("brofx"))
            .TextLayout.TextLines[0].TextRuns.Select(run => run.Text.ToString()));
        string tab = Drawn(window.GetVisualDescendants().OfType<TabStripTab>().Single(item => item.Tab == Active));
        Assert.StartsWith("brofx", tab);
        Assert.Contains("\u2026", tab);
        Assert.EndsWith("kitchen.ytd", tab);
        Assert.All(Editor.FolderList!.Rows.Zip(["bedroom", "kitchen"]), row => Assert.EndsWith(row.Second, Drawn(row.First)));
    }

    [AvaloniaFact]
    public void ADoubleClickOnTheTemporaryTabKeepsIt()
    {
        Activate(Open(), "a.ytd");
        window.CaptureRenderedFrame()?.Dispose();
        TabStripTab tab = window.GetVisualDescendants().OfType<TabStripTab>().Single(item => item.Tab == Active);
        TextBlock title = tab.GetVisualDescendants().OfType<TextBlock>().First(text => text.Text == "a.ytd");
        Assert.Equal(FontStyle.Italic, title.FontStyle);
        Click(tab);
        Assert.True(Active.IsTemporary);
        Click(tab);
        Assert.False(Active.IsTemporary);
        Assert.Equal(FontStyle.Normal, title.FontStyle);
    }

    [AvaloniaFact]
    public void OpeningAGameFromAFilesTabLeavesTheFile()
    {
        Activate(Open(), "a.ytd");
        Tabs.TabToOpenIn();
        Assert.Equal("Home a.ytd~ >New tab", Strip());
    }

    [AvaloniaFact]
    public async Task AnArchiveOpenedFromAFilesTabTakesATabOnceItIsPicked()
    {
        Activate(Open(), "a.ytd");
        // Cancelled, nothing is left behind.
        await Tabs.OpenArchiveDialog();
        Assert.Equal("Home >a.ytd~", Strip());
        Dialogs.OpenFiles.Enqueue([Path.Combine(Work, "cars.rpf")]);
        await Tabs.OpenArchiveDialog();
        Assert.Equal(3, Tabs.Tabs.Count);
        Assert.Equal("cars.rpf", Active.ArchiveName);
    }

    [AvaloniaFact]
    public void TheMenusHoldTheFilesOwnCommands()
    {
        Activate(Open(), "a.ytd");
        MenuRow menus = ((ExplorerScreen)window.ExplorerScreenHost.Content!).Menu;
        IEnumerable<string> Shown(MenuBarButton title) => menus.MenuFor(title).Items.Cast<Control>().Where(item => item.IsVisible)
            .Select(item => (item as RetroMenuItem)?.Text ?? "-");
        Assert.Equal(["New tab", "-", "Open game", "Open", "Open recent", "-", "Save", "Save as…", "-", "Import images…", "Extract all textures…", "-", "Exit"],
            Shown(menus.FileButton));
        Assert.Equal(["Undo", "-", "Copy image", "Paste image…", "Remove duplicates by name", "-", "Settings…"], Shown(menus.EditButton));
        Edit();
        menus.Toggle(menus.EditButton);
        TestWait.Pump(50);
        RetroMenuItem undo = menus.MenuFor(menus.EditButton).Items.OfType<RetroMenuItem>().First();
        Assert.StartsWith("Undo ", undo.Text);
        Assert.True(undo.IsEnabled);
        menus.Toggle(menus.EditButton);

        Tabs.ActivateTab(0);
        Assert.Contains("Delete", Shown(menus.EditButton));
        Assert.DoesNotContain("Undo", Shown(menus.EditButton));
        Assert.DoesNotContain("Save", Shown(menus.FileButton));
    }

    [AvaloniaFact]
    public void AFoundFileOpensBesideItsSearch()
    {
        ExplorerViewModel.SearchDelay = 0;
        ExplorerViewModel folder = Open();
        folder.BeginSearch(SearchScope.Everywhere);
        folder.SetSearchText("zentorno");
        TestWait.Until(() => folder.EntriesModel.Count == 1, "the file found");
        folder.ActivateEntry(0);
        Loaded();
        Assert.Equal("zentorno.ytd", Active.TabTitle);
        Assert.Equal("cars.rpf\\vehicles", Active.AddressText);
        Assert.Equal("zentorno_body", Active.TextureViewer.SelectedName);
        Press(PhysicalKey.Escape);
        Assert.Same(folder, Active);
        Assert.True(folder.IsSearching);
    }

    [AvaloniaFact]
    public void ARecentFileOpensInATabOfItsOwn()
    {
        ExplorerViewModel folder = Open();
        Activate(folder, "a.ytd");
        RecentFile recent = Assert.Single(RecentFile.Read());
        Tabs.CloseTab(1);
        TestWait.Until(() => Tabs.Tabs.Count == 1, "the file's tab closed");
        folder.GoToAddress("cars.rpf\\vehicles");
        Tabs.OpenRecentFile(recent);
        Loaded();
        Assert.Equal("vehicles >a.ytd~", Strip());
    }

    [AvaloniaFact]
    public void SavedAsAnotherFileTheTabIsThatFiles()
    {
        Activate(Open(), "a.ytd");
        string copy = Path.Combine(Work, "copy.ytd"), away = Path.Combine(Trash, "away.ytd");
        var dialogs = new HikariHopper.Tests.Textures.FakeDialogs { SaveFile = copy };
        Active.TextureViewer.Dialogs = dialogs;
        _ = Active.TextureViewer.SaveYtdAs();
        TestWait.Until(() => Active.TabTitle == "copy.ytd" && !Active.EntryOperationBusy, "the copy saved");
        Assert.True(Active.FileInFolder);
        Assert.Equal(["copy.ytd"], Editor.Toolbar.PathSegments.Select(segment => segment.Label));
        // Outside the game, no folder of the tab's holds it: its whole path is shown.
        dialogs.SaveFile = away;
        _ = Active.TextureViewer.SaveYtdAs();
        TestWait.Until(() => Active.TabTitle == "away.ytd" && !Active.EntryOperationBusy, "the second copy saved");
        Assert.Equal([away], Editor.Toolbar.PathSegments.Select(segment => segment.Label));
    }

    [AvaloniaFact]
    public void TheListSlidesShutAndBackOpen()
    {
        Activate(Open(), "a.ytd");
        Active.SetFoldersVisible(true);
        TestWait.Until(() => Editor.FolderHandle.IsVisible, "the list to slide open");
        window.CaptureRenderedFrame()?.Dispose();
        TextureEditor editor = Editor;
        double width = editor.FolderFrame.Bounds.Width;
        TimeSpan speed = SidePanelSlide.Duration;
        SidePanelSlide.Duration = TimeSpan.FromMilliseconds(1200);
        try
        {
            Active.SetFoldersVisible(false);
            TestWait.Pump(600);
            Assert.InRange(editor.FolderFrame.Bounds.Width, 1, width - 1);
            TestWait.Until(() => !editor.FolderFrame.IsVisible, "the list to slide shut");

            // Asked back, it comes out to the width it had.
            Active.SetFoldersVisible(true);
            TestWait.Pump(600);
            Assert.InRange(editor.FolderFrame.Bounds.Width, 1, width - 1);
            TestWait.Until(() => editor.FolderHandle.IsVisible, "the list to slide open");
            window.CaptureRenderedFrame()?.Dispose();
            Assert.Equal(width, editor.FolderFrame.Bounds.Width, 1);
        }
        finally
        {
            SidePanelSlide.Duration = speed;
        }
    }

    private void Click(Control control)
    {
        Point at = control.TranslatePoint(new Point(30, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        Loaded();
        window.CaptureRenderedFrame()?.Dispose();
    }
}
