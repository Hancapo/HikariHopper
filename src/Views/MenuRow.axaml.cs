using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia;
using HikariHopper.Core;
using HikariHopper.ViewModels;
using HikariHopper.Views.Controls;

namespace HikariHopper.Views;

/// <summary>
/// The File/Edit/View/Go/Tools/Help menu bar (port of <c>MenuRow.qml</c>) with its window shortcuts and
/// the Settings, Keyboard shortcuts and About windows. Its DataContext is the
/// <see cref="ExplorerTabsViewModel"/>; the menus act on <see cref="ExplorerTabsViewModel.ActiveBridge"/>.
/// </summary>
public partial class MenuRow : UserControl
{
    // QML: readonly property int popupOpticalOffset: 0
    private const double PopupOpticalOffset = 0;


    private readonly Dictionary<MenuBarButton, RetroMenu> menus = [];
    private readonly MenuBar? bar;
    // The menu open as a window of its own, over a world, and its title.
    private DropdownWindow? window;
    private MenuBarButton? windowTitle;
    private SettingsDialog? settingsDialog;
    private ShortcutsDialog? shortcutsDialog;
    private AboutDialog? aboutDialog;
    private HashColliderDialog? hashCollider;

    public MenuRow()
    {
        InitializeComponent();
        Updates = new UpdateFlow(this, () => Tabs);
        Bind(FileButton, "FileMenu");
        Bind(EditButton, "EditMenu");
        Bind(ViewButton, "ViewMenu");
        // The toolbar's item is ticked as the setting is, which T and the status bar's switch change too.
        var viewMenu = (RetroMenu)Resources["ViewMenu"]!;
        viewMenu.Opening += (_, _) =>
        {
            foreach (RetroMenuItem item in viewMenu.Items.OfType<RetroMenuItem>().Where(item => item.Text == "Toolbar"))
                item.IsChecked = Core.WorldToolSettings.Toolbar;
        };
        Bind(GoButton, "GoMenu");
        Bind(ToolsButton, "ToolsMenu");
        Bind(HelpButton, "HelpMenu");
        OpenGameItem = menus[FileButton].Items.OfType<RetroMenuItem>().First(item => item.Tag is "OpenGame");
        openRecent = menus[FileButton].Items.OfType<RetroMenuItem>().Single(item => item.Tag is "OpenRecent");
        openRecent.SubmenuWidth = RecentMenuWidth;
        // A change while its rows are open (a game loading in another tab) waits until they close, so the rows under the
        // pointer stay put.
        OpenGameItem.PropertyChanged += (_, e) =>
        {
            if (e.Property == MenuItem.IsSubMenuOpenProperty && !OpenGameItem.IsSubMenuOpen && gamesStale)
                RefreshGames();
        };
        RefreshGames();
        // A menu bar's clicks, pointing and keys, as the viewers' bars have them.
        bar = MenuBar.Attach(this, [.. menus.Select(pair => new MenuBar.Title(pair.Key, pair.Value,
            () => pair.Value.IsOpen || windowTitle == pair.Key, () => Open(pair.Key), () => Close(pair.Key)))]);

        WindowShortcuts.Register(this,
            new WindowShortcut("Ctrl+T", () => Tabs?.NewTab()),
            new WindowShortcut("Ctrl+Shift+T", () => Tabs?.CanReopenClosedTab == true, () => Tabs?.ReopenClosedTab()),
            new WindowShortcut("Ctrl+O", () => Tabs is { } tabs && ConfiguredGameAvailable(tabs), () => Tabs?.TabToOpenIn().OpenConfiguredGame("")),
            new WindowShortcut("Ctrl+Shift+O", () => _ = Tabs?.OpenArchiveDialog()),
            new WindowShortcut("Ctrl+Shift+D", () => Tabs is { } tabs && CanOpenFolder(tabs), OpenFolder),
            new WindowShortcut("Ctrl+W", () => Tabs?.CloseActiveTab()),
            // The files' shortcuts, not while the tab shows its world or a file: the files aren't shown.
            new WindowShortcut("Ctrl+C", () => Bridge is { HasSelection: true, FilesShown: true }, () => _ = Bridge?.CopySelection()),
            new WindowShortcut("Ctrl+V", () => Bridge?.FilesShown == true, () => _ = Bridge?.Paste()),
            new WindowShortcut("Ctrl+Shift+C", () => Bridge is { HasSelection: true, InWorld: false }, () => Bridge?.CopySelectedPath()),
            new WindowShortcut("Ctrl+Shift+E", () => Bridge?.CanShowInExplorer == true, () => Bridge?.ShowInExplorer()),
            // The world's changes, from its panels as from its view.
            new WindowShortcut("Ctrl+Z", () => World?.CanUndo == true, () => World?.Undo()),
            new WindowShortcut("Ctrl+Y", () => World?.CanRedo == true, () => World?.Redo()),
            new WindowShortcut("Ctrl+Shift+Z", () => World?.CanRedo == true, () => World?.Redo()),
            // A game with a world: its tab's other side.
            new WindowShortcut("F6", () => Bridge?.HasWorld == true, () => Bridge?.ToggleFace()));
    }

    /// <summary>QML <c>searchRequested</c>: Edit › Search current location….</summary>
    public event EventHandler? SearchRequested;

    private ExplorerTabsViewModel? Tabs => DataContext as ExplorerTabsViewModel;

    private ExplorerViewModel? Bridge => Tabs?.ActiveBridge;

    /// <summary>The menu shown under <paramref name="button"/>.</summary>
    internal RetroMenu MenuFor(MenuBarButton button) => menus[button];

    private static bool ConfiguredGameAvailable(ExplorerTabsViewModel tabs) =>
        tabs.GamePathSettings.AnyPathValid;

    // A folder opens with the tab's game, or one set up.
    private static bool CanOpenFolder(ExplorerTabsViewModel tabs) => tabs.ActiveBridge.HasGame || ConfiguredGameAvailable(tabs);

    private void OpenFolder()
    {
        if (Tabs is { } tabs)
            _ = FolderOpening.Pick(this, tabs);
    }

    private void Bind(MenuBarButton button, string key)
    {
        var menu = (RetroMenu)Resources[key]!;
        menus[button] = menu;
        menu.Opened += (_, _) => button.MenuOpen = true;
        menu.Closed += (_, _) =>
        {
            button.MenuOpen = false;
            bar?.Closed(button);
        };
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        foreach (RetroMenu menu in menus.Values)
            menu.DataContext = DataContext;
        if (gamesFrom is not null)
        {
            gamesFrom.PropertyChanged -= OnTabsPropertyChanged;
            gamesFrom.GamePathSettings.PathsChanged -= OnPathsChanged;
        }
        gamesFrom = Tabs;
        if (gamesFrom is not null)
        {
            gamesFrom.PropertyChanged += OnTabsPropertyChanged;
            gamesFrom.GamePathSettings.PathsChanged += OnPathsChanged;
        }
        RefreshGames();
    }

    // The tabs whose games File › Open game lists; whether they changed while its rows were open.
    private ExplorerTabsViewModel? gamesFrom;
    private bool gamesStale;

    /// <summary>File › Open game: the games as the start page lists them, a heading each, their installs under it.</summary>
    internal RetroMenuItem OpenGameItem { get; }

    private void OnTabsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ExplorerTabsViewModel.RecentGames))
            RefreshGames();
    }

    private void OnPathsChanged(object? sender, EventArgs e) => RefreshGames();

    // Each game's installs, as the start page has them: one set up opens; one that isn't is dimmed and goes to Settings.
    // Ctrl+O is shown on the one it opens.
    private void RefreshGames()
    {
        gamesStale = OpenGameItem.IsSubMenuOpen;
        if (gamesStale)
            return;
        ExplorerTabsViewModel? tabs = Tabs;
        GamePathSettings? paths = tabs?.GamePathSettings;
        string configured = tabs is not null && ConfiguredGameAvailable(tabs) ? GameSettings.ConfiguredGameRootToOpen() : "";
        OpenGameItem.Items.Clear();
        foreach ((SupportedGame game, IReadOnlyList<LauncherEntry> entries) in
            GameCatalog.Launcher(edition => paths?.PathFor(edition) ?? "", tabs?.RecentGames.Select(recent => recent.Path) ?? []))
        {
            OpenGameItem.Items.Add(new RetroMenuSection { Text = game.Title.ToUpperInvariant() });
            foreach (LauncherEntry entry in entries)
            {
                var item = new RetroMenuItem
                {
                    Text = entry.Title,
                    Mark = new EditionMark { Edition = entry.Edition.Length > 0 ? entry.Edition : game.Editions[^1].Id },
                    Dimmed = !entry.SetUp,
                    ShortcutText = !entry.SetUp ? "Settings…"
                        : configured.Length > 0 && SamePath(entry.Path, configured) ? "Ctrl+O" : "",
                };
                item.Triggered += (_, _) =>
                {
                    if (entry.SetUp)
                        Tabs?.TabToOpenIn().OpenGameAsync(entry.Path);
                    else
                        OpenSettings();
                };
                OpenGameItem.Items.Add(item);
            }
        }
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)),
            StringComparison.OrdinalIgnoreCase);

    private void OnMenuButton(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuBarButton button)
            bar?.Toggle(button);
    }

    /// <summary>Opens or closes a title's menu, as a click on the title does.</summary>
    internal void Toggle(MenuBarButton button) => bar?.Toggle(button);

    /// <summary>The menu open as a window of its own, over a world; none when none is.</summary>
    internal DropdownWindow? OpenWindow => window;

    private void Open(MenuBarButton button)
    {
        if (button == FileButton)
            RefreshRecentFiles();
        // What Undo undoes, said in it.
        string undo = Textures?.UndoLabel ?? "";
        menus[EditButton].Items.OfType<RetroMenuItem>().First(item => item.Tag is "UndoTextures").Text =
            undo.Length == 0 ? "Undo" : $"Undo {char.ToLowerInvariant(undo[0])}{undo[1..]}";
        RefreshViewerItems();
        foreach (RetroMenuItem item in menus[EditButton].Items.OfType<RetroMenuItem>().Where(item => item.Tag is "UndoWorld" or "RedoWorld"))
            item.IsEnabled = item.Tag is "UndoWorld" ? World?.CanUndo == true : World?.CanRedo == true;
        RetroMenu menu = menus[button];
        // Over a world or a model, a window of its own, as the viewers' menus are: the 3D view is a native window, which
        // would cover a menu drawn in the main window, so it would have to hide while the menu is open.
        if (Bridge?.Shows3D == true)
        {
            OpenAsWindow(button, menu);
            return;
        }
        // The menu hangs from its title: its frame starts at the title's bottom-left corner and leaves
        // the title's width open on top, so the two read as one surface. The popup is anchored to the
        // window, since a popup anchored to a control ignores a placement rectangle outside it.
        menu.ConnectionWidth = button.Bounds.Width;
        Control target = TopLevel.GetTopLevel(this) ?? (Control)this;
        Point at = button.TranslatePoint(new Point(PopupOpticalOffset, button.Bounds.Height), target) ?? default;
        menu.Open(target, at.X, at.Y);
    }

    private void OpenAsWindow(MenuBarButton button, RetroMenu menu)
    {
        if (DropdownWindow.OpenMenu(button, menu) is not { } shown)
            return;
        window = shown;
        windowTitle = button;
        button.MenuOpen = true;
        // Its window takes the keyboard: its keys go to the bar first, as the main window's do for a menu drawn in it.
        if (bar is not null)
            shown.AddHandler(KeyDownEvent, bar.OnKeyDown, RoutingStrategies.Tunnel);
        // A menu drawn in the main window closes when one of its items is clicked; one in a window of its own is closed
        // here, once the item has done what it does.
        // Closed by an item or a shortcut rather than by a press outside it, which may be on its title.
        bool done = false;
        shown.AddHandler(MenuItem.ClickEvent, (_, _) =>
        {
            done = true;
            shown.Close();
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        // The keys neither the bar nor the menu takes go on to the main window, whose shortcuts (Ctrl+T, F6, Alt+Left…)
        // work as they do while a menu drawn in it is open; one that runs closes the menu.
        shown.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Handled || TopLevel.GetTopLevel(this) is not { } main)
                return;
            var passed = new Avalonia.Input.KeyEventArgs
            {
                RoutedEvent = KeyDownEvent,
                Key = e.Key,
                KeyModifiers = e.KeyModifiers,
                PhysicalKey = e.PhysicalKey,
                KeySymbol = e.KeySymbol,
                KeyDeviceType = e.KeyDeviceType,
            };
            main.RaiseEvent(passed);
            if (!passed.Handled)
                return;
            e.Handled = true;
            done = true;
            shown.Close();
        }, RoutingStrategies.Bubble);
        shown.Closed += (_, _) =>
        {
            button.MenuOpen = false;
            // Another title's menu may have opened in its place meanwhile.
            if (window != shown)
                return;
            window = null;
            windowTitle = null;
            // Taken from it, by a click on its title among others: that click doesn't open it again.
            if (!done)
                bar?.Closed(button);
        };
    }

    private void Close(MenuBarButton button)
    {
        if (windowTitle == button)
            window?.Close();
        else
            menus[button].Close();
    }

    private void OnNewTab(object? sender, RoutedEventArgs e) => Tabs?.NewTab();

    private void OnOpenArchive(object? sender, RoutedEventArgs e) => _ = Tabs?.OpenArchiveDialog();

    private void OnOpenFolder(object? sender, RoutedEventArgs e) => OpenFolder();

    private void OnCloseArchive(object? sender, RoutedEventArgs e) => Bridge?.CloseArchiveOrFolder();

    // ---- A texture dictionary's own commands, on its tab ----

    private TextureViewerViewModel? Textures => Bridge is { IsTextureTab: true } file ? file.TextureViewer : null;

    private void OnSaveTextures(object? sender, RoutedEventArgs e) => Textures?.SaveYtd();

    private void OnSaveTexturesAs(object? sender, RoutedEventArgs e) => _ = Textures?.SaveYtdAs();

    private void OnImportImages(object? sender, RoutedEventArgs e) => _ = Textures?.ImportImagesFromFiles();

    private void OnExtractTextures(object? sender, RoutedEventArgs e) => _ = Textures?.ExtractAll();

    private void OnUndoTextures(object? sender, RoutedEventArgs e) => Textures?.Undo();

    private void OnCopyImage(object? sender, RoutedEventArgs e) => Textures?.CopySelectedImage();

    private void OnPasteImage(object? sender, RoutedEventArgs e) => _ = Textures?.RequestPasteImage();

    private void OnRemoveDuplicates(object? sender, RoutedEventArgs e) => Textures?.RemoveDuplicatesByName();

    // ---- The world's own commands, while the tab shows it ----

    /// <summary>The view of the active tab's world; set by the screen, which has it.</summary>
    internal Func<WorldView?>? WorldShown { get; set; }

    private WorldView? World => Bridge?.InWorld == true ? WorldShown?.Invoke() : null;

    private void OnUndoWorld(object? sender, RoutedEventArgs e) => World?.Undo();

    private void OnRedoWorld(object? sender, RoutedEventArgs e) => World?.Redo();

    // ---- A model's or a text's own commands, on its tab ----

    /// <summary>The menus of the viewer of a tab that shows a model or a text; set by the session, which has them.</summary>
    internal Func<ExplorerViewModel, ViewerMenuRow?>? ViewerMenusOf { get; set; }

    private ViewerMenuRow? ViewerMenus => Bridge is { HasViewer: true } tab ? ViewerMenusOf?.Invoke(tab) : null;

    // The file's items are its viewer's, by the menu they're in and what they say: each can be used when the viewer's can.
    private void RefreshViewerItems()
    {
        if (ViewerMenus is not { } viewer)
            return;
        foreach (RetroMenuItem item in menus.Values.SelectMany(menu => menu.Items.OfType<RetroMenuItem>()))
            if (item.Tag is string tag && tag.StartsWith("Viewer:", StringComparison.Ordinal))
                item.IsEnabled = viewer.CanRun(tag["Viewer:".Length..], item.Text);
    }

    private void OnViewerItem(object? sender, RoutedEventArgs e)
    {
        if (sender is RetroMenuItem { Tag: string tag } item)
            ViewerMenus?.Run(tag["Viewer:".Length..], item.Text);
    }

    private void OnExit(object? sender, RoutedEventArgs e)
    {
        // As the close button does: the window asks about unsaved files first, and the app ends when it has closed.
        if (TopLevel.GetTopLevel(this) is Window window)
            window.Close();
        else if (Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.Shutdown();
    }

    private void OnCopy(object? sender, RoutedEventArgs e) => _ = Bridge?.CopySelection();

    private void OnPaste(object? sender, RoutedEventArgs e) => _ = Bridge?.Paste();

    private void OnCopyName(object? sender, RoutedEventArgs e) => Bridge?.CopySelectedName();

    private void OnCopyPath(object? sender, RoutedEventArgs e) => Bridge?.CopySelectedPath();

    private void OnDelete(object? sender, RoutedEventArgs e)
    {
        // Qt.callLater(bridge.requestDeleteSelection): after the menu has closed.
        ExplorerViewModel? bridge = Bridge;
        Dispatcher.UIThread.Post(() => bridge?.RequestDeleteSelection());
    }

    private void OnSelectAll(object? sender, RoutedEventArgs e) => Bridge?.SelectAllEntries();

    private void OnSearch(object? sender, RoutedEventArgs e) => SearchRequested?.Invoke(this, EventArgs.Empty);

    private void OnSettings(object? sender, RoutedEventArgs e) => OpenSettings();

    /// <summary>Shows Settings, for the menu and the start page's links.</summary>
    internal void OpenSettings()
    {
        if (Tabs is not { } tabs)
            return;
        settingsDialog ??= new SettingsDialog(tabs) { CheckForUpdatesNow = over => Updates.CheckByHand(over) };
        settingsDialog.Present(this);
    }

    /// <summary>The sheets this menu row opens, once they have been opened.</summary>
    internal SettingsDialog? Settings => settingsDialog;

    /// <summary>The app's updates: Help's check, and the one at startup.</summary>
    internal UpdateFlow Updates { get; }

    private void OnListView(object? sender, RoutedEventArgs e) => Bridge?.SetViewMode("list");

    private void OnGridView(object? sender, RoutedEventArgs e) => Bridge?.SetViewMode("grid");

    // The item's state says the side, so its own update from the tab doesn't flip it back.
    private void OnWorldToggled(object? sender, RoutedEventArgs e)
    {
        if (sender is not RetroMenuItem item)
            return;
        if (item.IsChecked)
            Bridge?.ShowWorld();
        else
            Bridge?.ShowFiles();
    }

    // The World side's toolbar, for every tab: the item's own state says which.
    private void OnToolbarToggled(object? sender, RoutedEventArgs e)
    {
        if (sender is RetroMenuItem item)
            Core.WorldToolSettings.Toolbar = item.IsChecked;
    }

    private void OnFoldersToggled(object? sender, RoutedEventArgs e)
    {
        if (sender is RetroMenuItem item)
            Bridge?.SetFoldersVisible(item.IsChecked);
    }

    private void OnBack(object? sender, RoutedEventArgs e) => Bridge?.GoBack();

    private void OnForward(object? sender, RoutedEventArgs e) => Bridge?.GoForward();

    private void OnUp(object? sender, RoutedEventArgs e) => Bridge?.GoUp();

    private void OnHashCollider(object? sender, RoutedEventArgs e)
    {
        var provider = Bridge?.Provider;
        string root = provider is { HasGame: true } ? provider.LoosePath
            : provider is { HasArchive: true } ? provider.ArchivePath : GameSettings.ConfiguredGameRootToOpen();
        (hashCollider ??= new HashColliderDialog()).Open(this, root);
    }

    private void OnShortcuts(object? sender, RoutedEventArgs e) => (shortcutsDialog ??= new ShortcutsDialog()).Present(this);

    private void OnCheckForUpdates(object? sender, RoutedEventArgs e) => _ = Updates.CheckByHand();

    private void OnAbout(object? sender, RoutedEventArgs e) => (aboutDialog ??= new AboutDialog()).Present(this);

    // The app's logs in Explorer (Infrastructure/AppLog.cs), the folder made if nothing has been written there yet.
    private async void OnOpenLogs(object? sender, RoutedEventArgs e)
    {
        var folder = new DirectoryInfo(Infrastructure.AppLog.Folder);
        folder.Create();
        await SettingsDialog.OpenFolder(TopLevel.GetTopLevel(this), folder);
    }
}
