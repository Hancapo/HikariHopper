using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Hikari;
using FiveFury.Bounds;
using FiveFury.Ybn;
using FiveFury.Ynv;
using HikariHopper.Core;
using HikariHopper.ViewModels;
using HikariHopper.Views;
using Kit = HikariHopper.Tests.Textures.TextureTestKit;

namespace HikariHopper.Tests;

/// <summary>Models in tabs of their own, beside the texture dictionaries': one view for the models that go by.</summary>
[Collection(ExplorerCollection.Name)]
public sealed class ModelTabTests : ExplorerTestBase
{
    private readonly MainWindow window = new() { Width = 1400, Height = 860 };
    private readonly ExplorerSession session = new();

    private ExplorerTabsViewModel Tabs => session.Tabs;

    private ExplorerViewModel Active => Tabs.ActiveBridge;

    private ModelPage Page => Assert.IsType<ModelPage>(((ExplorerScreen)window.ExplorerScreenHost.Content!).Page);

    private ModelViewer Viewer => Page.Viewer!;

    private ExplorerViewModel Open(params string[] names)
    {
        MakeGame();
        foreach (string name in names.Length > 0 ? names : ["a.ydr", "b.ydr", "c.ydr", "t.ytd"])
            File.WriteAllBytes(Path.Combine(Work, name), name.EndsWith(".ytd") ? Kit.Bytes(Kit.Dictionary("paint")) : ShaderValuesTests.Triangle());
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
        if (session.ModelPageOf(Active)?.Viewer is { } viewer)
            TestWait.Until(() => viewer.Reading.IsCompleted, "the model read");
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

    // Changes a shader value of the triangle, as its card does.
    private void Edit()
    {
        Assert.True(Viewer.PickAt(new System.Numerics.Vector3(.2f, .2f, 3), -System.Numerics.Vector3.UnitZ));
        Assert.True(Viewer.OpenShaderValues());
        TestWait.Pump(50);
        ScrubField field = Viewer.Card.Field("bumpiness")!;
        field.StartTyping();
        field.Editor!.Text = "2.5";
        field.FinishTyping(keep: true);
        Viewer.FlushEdits();
        TestWait.Pump(50);
    }

    [AvaloniaFact]
    public void ModelsAndDictionariesShareTheTemporaryTab()
    {
        ExplorerViewModel folder = Open();
        Activate(folder, "a.ydr");
        Assert.Equal("Home >a.ydr~", Strip());
        Assert.False(ModalOverlay.IsOpen(window));
        Assert.NotNull(Viewer.Surfaces);
        Tabs.ActivateTab(0);
        Activate(folder, "t.ytd");
        Assert.Equal("Home >t.ytd~", Strip());
        Assert.IsType<TextureEditor>(((ExplorerScreen)window.ExplorerScreenHost.Content!).Page);
        Assert.Empty(session.ModelViewers);
        Tabs.ActivateTab(0);
        Activate(folder, "b.ydr");
        Assert.Equal("Home >b.ydr~", Strip());
        Assert.False(Active.TextureViewer.HasDocument);
        // Kept, the next has a tab of its own.
        Tabs.KeepTab(1);
        Tabs.ActivateTab(0);
        Activate(folder, "c.ydr");
        Assert.Equal("Home b.ydr >c.ydr~", Strip());
        // One open already is shown where it is.
        Tabs.ActivateTab(0);
        Activate(folder, "b.ydr");
        Assert.Equal("Home >b.ydr c.ydr~", Strip());
    }

    [AvaloniaFact]
    public void TheViewStaysAsModelsGoBy()
    {
        Activate(Open(), "a.ydr");
        ModelPage page = Page;
        ViewportHost view = page.View;
        ModelViewer first = Viewer;
        Window tools = first.ToolStripOverlay.Window!;
        view.SetTime(3);
        Press(PhysicalKey.PageDown);
        Assert.Equal("Home >b.ydr~", Strip());
        Assert.Same(page, Page);
        Assert.Same(view, Viewer.Viewport);
        Assert.NotSame(first, Viewer);
        Assert.True(first.Closing);
        // The tools' window is the next one's, never closed: with its own buttons in it.
        Assert.True(tools.IsVisible);
        Assert.Same(tools, Viewer.ToolStripOverlay.Window);
        Assert.Same(tools, TopLevel.GetTopLevel(Viewer.ShadowsButton));
        // The time of day stays as it was put.
        Assert.Equal(3, Viewer.Hours);
        Assert.Equal("03:00", Viewer.TimeButton.Text);
        // Only models are gone through, round to the first.
        Press(PhysicalKey.PageDown);
        Press(PhysicalKey.PageDown);
        Assert.Equal("Home >a.ydr~", Strip());
        Press(PhysicalKey.PageUp);
        Assert.Equal("Home >c.ydr~", Strip());
        // Escape goes back and leaves it open.
        Press(PhysicalKey.Escape);
        Assert.Equal(">Home c.ydr~", Strip());
        Assert.False(tools.IsVisible);
    }

    [AvaloniaFact]
    public void PartsAreOnTheRightAndTheFoldersFilesComeWhenAskedFor()
    {
        Activate(Open(), "a.ydr");
        window.CaptureRenderedFrame()?.Dispose();
        Assert.True(Viewer.PartsShown);
        double X(Control control) => control.TranslatePoint(default, window)!.Value.X;
        Assert.True(X(Viewer.Parts) > X(Page.View) + Page.View.Bounds.Width - 1);
        // The list is hidden until its button over the view is pressed, which stays to hide it again.
        Assert.Null(Page.FolderList);
        Assert.True(Page.FilesTabOverlay.IsShown);
        PixelPoint corner = Page.View.PointToScreen(default);
        Assert.Equal(corner, Page.FilesTabOverlay.Window!.Position);
        Assert.Equal(26, Page.FilesTab.Bounds.Width);
        Assert.Equal("chevron-right", Page.FilesTab.Chevron);
        Page.FilesTab.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        TestWait.Until(() => Page.FolderHandle.IsVisible, "the list to slide open");
        window.CaptureRenderedFrame()?.Dispose();
        Assert.True(Page.FilesTabOverlay.IsShown);
        Assert.True(Page.FilesTab.IsChecked);
        Assert.Equal("chevron-left", Page.FilesTab.Chevron);
        corner = Page.View.PointToScreen(default);
        Assert.Equal(corner, Page.FilesTabOverlay.Window!.Position);
        FolderFileList list = Page.FolderList!;
        Assert.Equal(["a.ydr", "b.ydr", "c.ydr"], list.Rows.Select(row => row.Item!.Name));
        Assert.True(X(list) < X(Page.View));

        // Switched, it lists the dictionaries, the model still shown; one clicked takes the tab.
        list.KindSwitch.Pick(1);
        window.CaptureRenderedFrame()?.Dispose();
        TestWait.Pump(50);
        Assert.Equal("t.ytd", Assert.Single(list.Rows).Item!.Name);
        Assert.Equal("Home >a.ydr~", Strip());
        list.Open("t.ytd", keep: false);
        Loaded();
        Assert.Equal("Home >t.ytd~", Strip());
        Assert.Equal(TabFileKind.Textures, Active.ListedKind);

        // The parts, hidden, are hidden for the next model too.
        Active.OpenFolderFile("b.ydr");
        Loaded();
        Assert.True(Viewer.PartsShown);
        Viewer.SetPartsShown(false);
        Press(PhysicalKey.PageDown);
        Assert.Equal("Home >c.ydr~", Strip());
        Assert.False(Viewer.PartsShown);
        Viewer.SetPartsShown(true);
    }

    [AvaloniaFact]
    public void AModelAndItsCollisionAreToldApartInTheList()
    {
        var box = new CommonFury.Numerics.Aabb3(new(0, 0, 0), new(1, 1, 1));
        Open("a.ydr", "b.ydr");
        File.WriteAllBytes(Path.Combine(Work, "a.ybn"), new Ybn(new BoundBox(box)).Write());
        Active.Refresh();
        Settle(Active);
        Active.SetFoldersVisible(true);
        Activate(Active, "a.ydr");
        Active.SetFoldersVisible(true);
        window.CaptureRenderedFrame()?.Dispose();
        FolderFileList list = Page.FolderList!;
        Assert.Equal(["a.ybn", "a.ydr", "b"], list.Rows.Select(row => list.LabelOf(row.Item!.Name)).Order());
        // No dictionaries to switch to.
        Assert.False(list.KindSwitch.IsVisible);
        // The collision has nothing of a drawable's.
        Active.OpenFolderFile("a.ybn");
        Loaded();
        Assert.False(Viewer.ToolStripOverlay.IsShown);
        Assert.False(Viewer.ModelTools.IsVisible);
        Assert.NotNull(Viewer.Marks);
    }

    [AvaloniaFact]
    public void AnEditedModelIsKeptAndAskedAboutAndSaved()
    {
        ExplorerViewModel folder = Open();
        Activate(folder, "a.ydr");
        Edit();
        Assert.Equal("Home >a.ydr*", Strip());
        Press(PhysicalKey.PageDown);
        Assert.Equal("Home a.ydr* >b.ydr~", Strip());
        // Each has a view of its own, as it was left.
        Tabs.ActivateTab(1);
        TestWait.Pump(50);
        Assert.True(Viewer.HasUnsavedChanges);
        Tabs.CloseTab(1);
        TestWait.Until(() => session.UnsavedPrompt is { IsOpen: true }, "the prompt about the edited model");
        session.UnsavedPrompt!.Close();
        TestWait.Until(() => session.UnsavedPrompt is null, "the prompt gone");
        Press(PhysicalKey.S, RawInputModifiers.Control);
        TestWait.Until(() => !Active.FileModified && !Active.EntryOperationBusy, "the save");
        Assert.Equal("Home >a.ydr b.ydr~", Strip());
        Tabs.CloseTab(1);
        TestWait.Until(() => Tabs.Tabs.Count == 2, "the tab closed");
        Assert.Null(session.UnsavedPrompt);
    }

    [AvaloniaFact]
    public void TheMenusHoldTheModelsCommandsInWindowsOverTheView()
    {
        Activate(Open(), "a.ydr");
        MenuRow menus = ((ExplorerScreen)window.ExplorerScreenHost.Content!).Menu;
        IEnumerable<string> Shown(MenuBarButton title) => menus.MenuFor(title).Items.Cast<Control>().Where(item => item.IsVisible)
            .Select(item => (item as RetroMenuItem)?.Text ?? "-");
        Assert.Equal(["New tab", "-", "Open game", "Open", "Open recent", "-", "Save", "Save as…", "-", "Extract all textures…", "-", "Exit"],
            Shown(menus.FileButton));
        Assert.Equal(["Undo", "Redo", "-", "Reset the picked shader's values", "Reset every shader value", "-", "Settings…"], Shown(menus.EditButton));
        // Each is one the viewer has, by its name.
        ViewerMenuRow viewers = Viewer.Menus;
        foreach (RetroMenuItem item in new[] { menus.FileButton, menus.EditButton }.SelectMany(title => menus.MenuFor(title).Items.OfType<RetroMenuItem>()))
            if (item.IsVisible && item.Tag is string tag && tag.StartsWith("Viewer:", StringComparison.Ordinal))
                Assert.Contains(item.Text, viewers.ItemsOf(tag["Viewer:".Length..]).Select(entry => entry.Text));
        RetroMenuItem Item(string text) => menus.MenuFor(menus.EditButton).Items.OfType<RetroMenuItem>().First(item => item.IsVisible && item.Text == text);
        menus.Toggle(menus.EditButton);
        TestWait.Pump(50);
        Assert.NotNull(menus.OpenWindow);
        Assert.False(Item("Undo").IsEnabled);
        menus.Toggle(menus.EditButton);
        TestWait.Pump(50);
        Edit();
        menus.Toggle(menus.EditButton);
        TestWait.Pump(50);
        Assert.True(Item("Undo").IsEnabled);
        // The view keeps drawing under it.
        Assert.True(Page.View.IsVisible);
        menus.Toggle(menus.EditButton);
        Press(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.False(Active.FileModified);
        // Kept all the same: it was edited.
        Assert.Equal("Home >a.ydr", Strip());
    }

    [AvaloniaFact]
    public void KeysPressedInTheViewReachTheWindow()
    {
        Activate(Open(), "a.ydr");
        void InView(string key)
        {
            Raise(Page.View, key);
            Loaded();
        }
        InView("PageDown");
        Assert.Equal("Home >b.ydr~", Strip());
        // Again, from the view the next model has.
        InView("PageDown");
        Assert.Equal("Home >c.ydr~", Strip());
        InView("Back");
        Assert.Equal(">Home c.ydr~", Strip());
        Tabs.ActivateTab(1);
        TestWait.Pump(50);
        InView("Alt+Left");
        Assert.Equal(">Home c.ydr~", Strip());
        Tabs.ActivateTab(1);
        TestWait.Pump(50);
        WindowShortcuts.Raise(window, Key.W, KeyModifiers.Control);
        TestWait.Until(() => Tabs.Tabs.Count == 1, "Ctrl+W to close the tab");
    }

    [AvaloniaFact]
    public void TypingInThePartsFilterIsntAShortcut()
    {
        Activate(Open(), "a.ydr");
        window.CaptureRenderedFrame()?.Dispose();
        Viewer.Parts.Filter.Focus();
        TestWait.Pump(20);
        Press(PhysicalKey.Backspace);
        Press(PhysicalKey.P);
        Assert.True(Viewer.PartsShown);
        Assert.Equal("Home >a.ydr~", Strip());
        // Escape leaves the field, then the model.
        Press(PhysicalKey.Escape);
        Assert.Equal("Home >a.ydr~", Strip());
        Press(PhysicalKey.P);
        Assert.False(Viewer.PartsShown);
        Press(PhysicalKey.P);
        Press(PhysicalKey.Escape);
        Assert.Equal(">Home a.ydr~", Strip());
    }

    [AvaloniaFact]
    public void AModelThatCantBeReadSaysWhyAndShowsNothingOfTheOneBefore()
    {
        Open();
        File.WriteAllBytes(Path.Combine(Work, "b.ydr"), [1, 2, 3, 4]);
        Activate(Active, "a.ydr");
        Assert.True(Viewer.ToolStripOverlay.IsShown);
        Press(PhysicalKey.PageDown);
        Assert.Equal("Home >b.ydr~", Strip());
        Assert.Contains("b.ydr", Viewer.Location);
        Assert.False(Viewer.ToolStripOverlay.IsShown);
        Assert.False(Viewer.PartsShown);
        Press(PhysicalKey.PageDown);
        Assert.True(Viewer.ToolStripOverlay.IsShown);
        Assert.True(Viewer.PartsShown);
    }

    private static void Raise(ViewportHost view, string key) => view.ForwardKey(key);

    [AvaloniaFact]
    public void A_texture_of_the_material_picked_opens_in_the_dictionary_it_is_found_in()
    {
        Open("z.ydr");
        File.WriteAllBytes(Path.Combine(Work, "a.ydr"), TestDrawables.Triangle(diffuseName: "wood"));
        File.WriteAllBytes(Path.Combine(Work, "lost.ydr"), TestDrawables.Triangle(diffuseName: "gone"));
        File.WriteAllBytes(Path.Combine(Work, "b.ytd"), Kit.Bytes(Kit.Dictionary("paint")));
        File.WriteAllBytes(Path.Combine(Work, "c.ytd"), Kit.Bytes(Kit.Dictionary("metal", "Wood", "glass")));
        Active.Refresh();
        Settle(Active);
        ExplorerViewModel folder = Active;
        Activate(folder, "a.ydr");
        ExplorerViewModel model = Active;

        // Nothing picked, there are none; the geometry's are in the menu, with what each is for.
        Assert.Empty(Viewer.MaterialTextures()!);
        Assert.True(Viewer.PickAt(new System.Numerics.Vector3(.2f, .2f, 3), -System.Numerics.Vector3.UnitZ));
        Viewer.Parts.OpenMenu(Viewer.Parts, new Point(10, 10));
        MenuRowItem[] Rows(DropdownWindow? of) => [.. of?.GetVisualDescendants().OfType<MenuRowItem>() ?? []];
        TestWait.Until(() => Rows(Viewer.Parts.Menu).Length > 0, "the menu's rows");
        Rows(Viewer.Parts.Menu).Single(row => row.Text == "Open texture").Trigger();
        TestWait.Until(() => Rows(Viewer.Parts.Menu!.Beside).Length > 0, "the textures");
        MenuRowItem texture = Assert.Single(Rows(Viewer.Parts.Menu!.Beside));
        Assert.Equal(("wood", "Diffuse"), (texture.Text, texture.Shortcut));
        texture.Trigger();
        TestWait.Until(() => Active.IsTextureTab, "the dictionary's tab");
        Kit.Settle(Active.TextureViewer);
        // The model's tab stays.
        Assert.Equal("Home a.ydr >c.ytd~", Strip());
        Assert.Equal("Wood", Picked(Active.TextureViewer));

        // Open already, it's picked there, whatever is being looked for in it.
        Active.TextureViewer.SelectTexture(0);
        Active.TextureViewer.TextureSearch = "glass";
        Tabs.ActivateTab(Tabs.Tabs.IndexOf(model));
        Loaded();
        Finished(Viewer.OpenTexture("wood"));
        Assert.Equal(("Home a.ydr >c.ytd~", "Wood", ""), (Strip(), Picked(Active.TextureViewer), Active.TextureViewer.TextureSearch));

        // One that none has is said, and nothing opens.
        Tabs.ActivateTab(0);
        Activate(folder, "lost.ydr");
        Finished(Viewer.OpenTexture("gone"));
        Assert.Equal("No texture dictionary has gone", Viewer.StatusText.Text);
        Assert.True(Active.IsModelTab);
    }

    [AvaloniaFact]
    public void A_texture_the_model_carries_is_shown_among_its_own()
    {
        ExplorerViewModel folder = Open("z.ydr");
        var texture = Kit.Red("own");
        File.WriteAllBytes(Path.Combine(Work, "a.ydr"), TestDrawables.Triangle(diffuse: texture));
        folder.Refresh();
        Settle(folder);
        Activate(folder, "a.ydr");
        Finished(Viewer.OpenTexture("own"));
        Assert.True(Active.IsModelTab);
        Assert.Equal((DetailsTab.Textures, "own"), (Viewer.Details.Tab, Picked(Viewer.Textures)));
    }

    private static string Picked(TextureViewerViewModel textures) => textures.TexturesModel[textures.SelectedIndex].Name;

    private static void Finished(Task task)
    {
        TestWait.Until(() => task.IsCompleted, "it done");
        task.GetAwaiter().GetResult();
    }
}
