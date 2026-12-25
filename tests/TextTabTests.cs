using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using HikariHopper.Core;
using HikariHopper.ViewModels;
using HikariHopper.Views;
using HikariHopper.Views.Controls;
using Kit = HikariHopper.Tests.Textures.TextureTestKit;

namespace HikariHopper.Tests;

/// <summary>Text files in tabs of their own, beside the texture dictionaries' and the models'.</summary>
[Collection(ExplorerCollection.Name)]
public sealed class TextTabTests : ExplorerTestBase
{
    private readonly MainWindow window = new() { Width = 1300, Height = 800 };
    private readonly ExplorerSession session = new();

    private ExplorerTabsViewModel Tabs => session.Tabs;

    private ExplorerViewModel Active => Tabs.ActiveBridge;

    private Control? Shown => ((ExplorerScreen)window.ExplorerScreenHost.Content!).Page;

    private TextPage Page => Assert.IsType<TextPage>(Shown);

    private TextViewer Viewer => Page.Viewer!;

    private ExplorerViewModel Open()
    {
        MakeGame();
        File.WriteAllText(Path.Combine(Work, "a.meta"), "<A>\r\n  <Item />\r\n</A>");
        File.WriteAllText(Path.Combine(Work, "b.txt"), string.Join('\n', Enumerable.Range(1, 400).Select(line => $"line {line}")));
        File.WriteAllText(Path.Combine(Work, "c.csv"), "model,price\nadder,1000\n");
        File.WriteAllBytes(Path.Combine(Work, "binary.meta"), [0x52, 0x53, 0x43, 0x07, 0, 0, 0, 1]);
        File.WriteAllBytes(Path.Combine(Work, "m.ydr"), ShaderValuesTests.Triangle());
        File.WriteAllBytes(Path.Combine(Work, "t.ytd"), Kit.Bytes(Kit.Dictionary("paint")));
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
        if (session.ModelPageOf(Active)?.Viewer is { } model)
            TestWait.Until(() => model.Reading.IsCompleted, "the model read");
        else
            Kit.Settle(Active.TextureViewer);
        TestWait.Pump(50);
    }

    private string Strip() => string.Join(' ', Tabs.Tabs.Select(tab =>
        (tab == Active ? ">" : "") + tab.TabTitle + (tab.IsTemporary ? "~" : "") + (tab.FileModified ? "*" : "")));

    private void Press(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        window.KeyReleaseQwerty(key, modifiers);
        Loaded();
    }

    private void Type(string text)
    {
        window.KeyTextInput(text);
        Loaded();
    }

    [AvaloniaFact]
    public void EveryKindOfFileSharesTheTemporaryTab()
    {
        ExplorerViewModel folder = Open();
        Activate(folder, "a.meta");
        Assert.Equal("Home >a.meta~", Strip());
        Assert.False(ModalOverlay.IsOpen(window));
        Assert.True(Viewer.Lines.IsFocused);
        TextViewer text = Viewer;

        // A model or a dictionary takes it, and the text goes.
        Active.OpenFolderFile("m.ydr");
        Loaded();
        Assert.Equal("Home >m.ydr~", Strip());
        Assert.IsType<ModelPage>(Shown);
        Assert.False(text.IsOpen);
        Assert.Empty(session.TextViewers);
        Active.OpenFolderFile("b.txt");
        Loaded();
        Assert.Equal("Home >b.txt~", Strip());
        Assert.Equal("line 1", Viewer.Document.Lines[0]);
        Assert.Empty(session.ModelViewers);
        Active.OpenFolderFile("t.ytd");
        Loaded();
        Assert.IsType<TextureEditor>(Shown);
        Assert.Empty(session.TextViewers);
        Active.OpenFolderFile("a.meta");
        Loaded();
        Assert.Equal("Home >a.meta~", Strip());
        Assert.False(Active.TextureViewer.HasDocument);
        Assert.NotNull(Viewer);
    }

    [AvaloniaFact]
    public void ATextTypedInIsKeptAndTheNextHasATabOfItsOwn()
    {
        ExplorerViewModel folder = Open();
        Activate(folder, "a.meta");
        Type("x");
        Assert.Equal("Home >a.meta*", Strip());
        // Backspace is the text's, not the way up.
        Press(PhysicalKey.Backspace);
        Assert.Equal("<A>", Viewer.Document.Lines[0]);
        Type("y");
        TextViewer first = Viewer;
        Tabs.ActivateTab(0);
        Activate(folder, "b.txt");
        Assert.Equal("Home a.meta* >b.txt~", Strip());
        Assert.Equal("y<A>", first.Document.Lines[0]);

        // Back on it, it is as it was left, and saves from there.
        Tabs.ActivateTab(1);
        Loaded();
        Assert.Same(first, Viewer);
        Assert.True(first.Lines.IsFocused);
        Press(PhysicalKey.S, RawInputModifiers.Control);
        TestWait.Until(() => first.Saving.IsCompleted, "the save");
        Loaded();
        Assert.Equal("Home >a.meta b.txt~", Strip());
        Assert.StartsWith("y<A>", File.ReadAllText(Path.Combine(Work, "a.meta")));
    }

    [AvaloniaFact]
    public void TheKeysStepThroughTheFolderAndGoBackToIt()
    {
        ExplorerViewModel folder = Open();
        Activate(folder, "b.txt");
        TextPage page = Page;
        // Page Down is the text's; with Ctrl it is the next text file, as large and wrapped as this one.
        Press(PhysicalKey.PageDown);
        Assert.True(Viewer.Lines.Caret.Line > 5);
        Viewer.SetWrap(true);
        Press(PhysicalKey.Equal, RawInputModifiers.Control);
        string zoom = Viewer.ZoomButton.Text!;
        Assert.NotEqual("100%", zoom);
        // Past binary.meta, which isn't one.
        Press(PhysicalKey.PageDown, RawInputModifiers.Control);
        Assert.Equal("Home >c.csv~", Strip());
        Assert.Same(page, Page);
        Assert.True(Viewer.ShowingTable);
        Assert.True(Viewer.Table.IsFocused);
        Assert.Equal(zoom, Viewer.ZoomButton.Text);
        Assert.True(Viewer.Lines.Wrap);
        Press(PhysicalKey.PageUp, RawInputModifiers.Control);
        Assert.Equal("Home >b.txt~", Strip());

        // Escape clears the find, then goes back to the folder and leaves the file open where it was.
        Press(PhysicalKey.F, RawInputModifiers.Control);
        Assert.True(Viewer.FindField.IsKeyboardFocusWithin);
        Type("line 300");
        Assert.Equal(1, Viewer.MatchCount);
        Press(PhysicalKey.Escape);
        Assert.Equal("Home >b.txt~", Strip());
        window.CaptureRenderedFrame()?.Dispose();
        double at = Viewer.TextScroller.Offset.Y;
        Assert.True(at > 1000);
        Press(PhysicalKey.Escape);
        Assert.Equal(">Home b.txt~", Strip());
        Tabs.ActivateTab(1);
        Loaded();
        window.CaptureRenderedFrame()?.Dispose();
        Assert.Equal(at, Viewer.TextScroller.Offset.Y);
        Assert.Equal(299, Viewer.Lines.Caret.Line);
        Press(PhysicalKey.ArrowLeft, RawInputModifiers.Alt);
        Assert.Equal(">Home b.txt~", Strip());
        // Ctrl+W closes the tab.
        Tabs.ActivateTab(1);
        Press(PhysicalKey.W, RawInputModifiers.Control);
        Assert.Equal(">Home", Strip());
    }

    [AvaloniaFact]
    public void AFileThatIsntTextOpensNoTabAndSaysWhy()
    {
        ExplorerViewModel folder = Open();
        Activate(folder, "binary.meta");
        Assert.Equal(">Home", Strip());
        Assert.Equal("binary.meta isn't a text file", folder.Status);
        // From the list beside a text, that one stays.
        Activate(folder, "a.meta");
        Active.OpenFolderFile("binary.meta");
        Loaded();
        Assert.Equal("Home >a.meta~", Strip());
        Assert.Equal("binary.meta isn't a text file", Viewer.StatusText.Text);
    }

    [AvaloniaFact]
    public void TheFoldersFilesComeWhenAskedForByWhatTheyAre()
    {
        Activate(Open(), "a.meta");
        window.CaptureRenderedFrame()?.Dispose();
        double X(Control control) => control.TranslatePoint(default, window)!.Value.X;
        Assert.Null(Page.FolderList);
        double inside = X(Page.FilesButton) - X(Viewer);
        Page.FilesButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        TestWait.Until(() => Page.FolderHandle.IsVisible, "the list to slide open");
        window.CaptureRenderedFrame()?.Dispose();
        Assert.True(Page.FilesButton.Sunken);
        Assert.Equal(inside, X(Page.FilesButton) - X(Viewer));
        FolderFileList list = Page.FolderList!;
        Assert.True(X(list) < X(Viewer));
        // Their extensions say what they are for.
        string[] named = [.. list.Rows.Select(row => list.LabelOf(row.Item!.Name)).Where(name => name.Length == 5 || name == "binary.meta")];
        Assert.Contains("b.txt", named);
        Assert.Contains("binary.meta", named);
        Assert.Equal(["Models", "Texture dictionaries", "Text files"], list.KindSwitch.Sides.Select(side => side.Label));
        Assert.Equal(2, list.KindSwitch.SelectedIndex);

        // The button stays as files go by.
        list.Open("c.csv", keep: false);
        Loaded();
        window.CaptureRenderedFrame()?.Dispose();
        Assert.Equal("Home >c.csv~", Strip());
        Assert.Same(Viewer, Page.FilesButton.FindAncestorOfType<TextViewer>());
        Assert.Equal(inside, X(Page.FilesButton) - X(Viewer));

        // Switched, it lists the models, one of which takes the tab.
        list.KindSwitch.Pick(0);
        TestWait.Pump(50);
        window.CaptureRenderedFrame()?.Dispose();
        Assert.Equal("m.ydr", Assert.Single(list.Rows).Item!.Name);
        list.Open("m.ydr", keep: false);
        Loaded();
        Assert.Equal("Home >m.ydr~", Strip());
        Assert.Equal(TabFileKind.Model, Active.ListedKind);
        Active.SetFoldersVisible(false);
    }

    [AvaloniaFact]
    public void TheWindowsMenusHoldTheTextsCommands()
    {
        Activate(Open(), "a.meta");
        MenuRow menus = ((ExplorerScreen)window.ExplorerScreenHost.Content!).Menu;
        IEnumerable<string> Items(MenuBarButton title) => menus.MenuFor(title).Items.Cast<Control>().Where(item => item.IsVisible)
            .Select(item => (item as RetroMenuItem)?.Text ?? "-");
        Assert.False(Viewer.Menus.IsEffectivelyVisible);
        Assert.Equal(["New tab", "-", "Open game", "Open", "Open recent", "-", "Save", "Save as…", "-", "Exit"], Items(menus.FileButton));
        Assert.Equal(["Undo", "Redo", "-", "Cut", "Copy", "Paste", "Select all", "-", "Find…", "Find next", "Find previous", "-", "Settings…"],
            Items(menus.EditButton));
        RetroMenuItem Item(string text) => menus.MenuFor(menus.EditButton).Items.OfType<RetroMenuItem>().Last(item => item.IsVisible && item.Text == text);

        // Undo once there is something to undo.
        menus.Toggle(menus.EditButton);
        TestWait.Pump(50);
        Assert.False(Item("Undo").IsEnabled);
        menus.Toggle(menus.EditButton);
        TestWait.Pump(400);
        Viewer.FocusBody();
        Type("x");
        menus.Toggle(menus.EditButton);
        TestWait.Pump(50);
        Assert.True(Item("Undo").IsEnabled);
        Click(Item("Undo"));
        Assert.Equal("<A>", Viewer.Document.Lines[0]);

        // Find has the keyboard once its menu is gone.
        menus.Toggle(menus.EditButton);
        TestWait.Pump(50);
        Click(Item("Find…"));
        Assert.False(menus.MenuFor(menus.EditButton).IsOpen);
        Assert.True(Viewer.FindField.IsKeyboardFocusWithin);
    }

    private void Click(Control item)
    {
        Point at = item.TranslatePoint(new Point(20, 8), TopLevel.GetTopLevel(item)!)!.Value;
        TopLevel over = TopLevel.GetTopLevel(item)!;
        over.MouseMove(at);
        over.MouseDown(at, MouseButton.Left);
        over.MouseUp(at, MouseButton.Left);
        // Past the time a click on the title is still the one that closed its menu.
        TestWait.Pump(400);
    }

    [AvaloniaFact]
    public void SavedAsAnotherFileTheTabIsThatFiles()
    {
        ExplorerViewModel folder = Open();
        Activate(folder, "a.meta");
        string copy = Path.Combine(Work, "copy.xml");
        Viewer.Dialogs = new HikariHopper.Tests.Textures.FakeDialogs { SaveFile = copy };
        Task<bool> saved = Viewer.SaveAs();
        TestWait.Until(() => saved.IsCompleted, "the save");
        Loaded();
        Assert.True(saved.Result);
        Assert.Equal("copy.xml", Active.TabTitle);
        Assert.Equal(copy, Active.FilePath);
        Assert.Equal("a.meta", folder.EntriesModel.Single(item => item.Name == "a.meta").Name);
    }

    [AvaloniaFact]
    public void AFoundOrRecentTextOpensInATabOfItsOwn()
    {
        ExplorerViewModel folder = Open();
        SaveArchive(Path.Combine(Work, "data.rpf"), ("notes/readme.txt", "hello"));
        folder.Refresh();
        Settle(folder);
        folder.GoToAddress(@"data.rpf\notes");
        Activate(folder, "readme.txt");
        Assert.Equal("notes >readme.txt~", Strip());
        // Saved into its RPF from its tab.
        Type("oh ");
        Assert.True(Viewer.Save());
        TestWait.Until(() => Viewer.Saving.IsCompleted, "the save");
        Loaded();
        Assert.Equal("notes >readme.txt", Strip());
        Press(PhysicalKey.W, RawInputModifiers.Control);
        Tabs.OpenRecentFile(RecentFile.Read().First());
        Loaded();
        Assert.Equal("notes >readme.txt~", Strip());
        Assert.Equal("oh hello", Viewer.Document.Text);
    }
}
