using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using HikariHopper.Core;

namespace HikariHopper.ViewModels;

// Only paths survive a close. The provider, its open archives and the viewers belong to the old tab.
internal sealed record TabLocation(string Game, string Folder, string Address, bool OpenFile = false)
{
    internal static TabLocation From(ExplorerViewModel tab, string? address = null) =>
        address is null && tab.IsFileTab ? tab.FileLocation : new(tab.GamePath, tab.FolderPath, tab.LocationAddress(address ?? tab.AddressText));

    internal void OpenIn(ExplorerViewModel tab)
    {
        if (Folder.Length > 0 && !string.Equals(tab.FolderPath, Folder, StringComparison.OrdinalIgnoreCase) && !tab.OpenFolder(Folder))
            return;
        if (Address.Length == 0 || !tab.GoToAddress(Address))
            return;
        if (OpenFile && string.Equals(tab.SelectedName, Path.GetFileName(Address), StringComparison.OrdinalIgnoreCase))
            tab.ActivateEntry(tab.SelectedIndex);
    }
}

/// <summary>
/// Independent explorer sessions exposed as browser-style tabs: the port of <c>tabs.py::ExplorerTabs</c>.
/// Coordinates writes between tabs that show the same files.
/// </summary>
public sealed partial class ExplorerTabsViewModel : ObservableObject
{
    private const int MaxRecentGames = 6;
    private const int MaxClosedTabs = 10;

    private static readonly string[] ActiveTabProperties =
        [nameof(ActiveIndex), nameof(ActiveBridge), nameof(ActiveEntryModel), nameof(ActiveTreeModel)];

    private readonly ObservableCollection<ExplorerViewModel> tabs = [];
    private readonly List<(int Row, TabLocation Location)> closedTabs = [];
    private readonly Dictionary<ExplorerViewModel, Action> unsubscribers = [];
    private int activeIndex = -1;

    public ExplorerTabsViewModel() => NewTab();

    /// <summary>The open tabs; each exposes <c>TabTitle</c>, <c>TabActive</c> and <c>TextureViewer</c>.</summary>
    public ObservableCollection<ExplorerViewModel> Tabs => tabs;

    public int ActiveIndex => activeIndex;

    // Clamped: a closing tab leaves the collection just before the index is updated.
    public ExplorerViewModel ActiveBridge => tabs[Math.Clamp(activeIndex, 0, tabs.Count - 1)];

    public GamePathSettings GamePathSettings { get; } = new();

    public ObservableCollection<EntryItem> ActiveEntryModel => ActiveBridge.EntriesModel;

    public ObservableCollection<TreeItem> ActiveTreeModel => ActiveBridge.TreeModel;

    /// <summary>Recently opened installations that still exist, newest first.</summary>
    public IReadOnlyList<RecentGame> RecentGames
    {
        get
        {
            var games = new List<RecentGame>();
            foreach (string path in RecentGamePaths())
            {
                if (!Directory.Exists(path))
                    continue;
                if (GameCatalog.Edition(GameSettings.GameEditionForPath(path)) is not { } edition)
                    continue;
                games.Add(new RecentGame(Path.GetFileName(Path.TrimEndingDirectorySeparator(path)), path, edition.ShortName));
            }
            return games;
        }
    }

    /// <summary>Whether startup should show the splash while a saved game loads.</summary>
    public static bool StartupSplashRequired() => GameSettings.GameRootToRestore().Length > 0;

    public void RestoreLastGame() => ActiveBridge.RestoreLastGame();

    /// <summary>
    /// Opens <paramref name="path"/> (a path as the address bar takes it) in a new tab on <paramref name="source"/>'s
    /// game or RPF, and shows that tab; <paramref name="source"/> stays as it is.
    /// </summary>
    private void OpenInNewTab(ExplorerViewModel source, string path) => OpenTab(TabLocation.From(source, path), tabs.Count);

    /// <summary>
    /// Opens a copy of the tab at <paramref name="row"/> just after it, and shows it: on the same game, folder or archive,
    /// at the same place (on its Files side, from a world); an empty tab for one with nothing open.
    /// </summary>
    public void DuplicateTab(int row)
    {
        if (row < 0 || row >= tabs.Count || tabs[row].IsFileTab)
            return;
        ExplorerViewModel source = tabs[row];
        if (!source.HasWorkspace)
        {
            int added = NewTab();
            if (row + 1 < tabs.Count)
                MoveTab(added, row + 1);
            return;
        }
        if (RefusedWhileWriting(source))
            return;
        // Its address, which says the RPF it is in as well as the folder there; its tree's branches as they are.
        OpenTab(TabLocation.From(source), row + 1, source);
    }

    internal bool CanReopenClosedTab => closedTabs.Count > 0;

    internal void ReopenClosedTab()
    {
        if (!CanReopenClosedTab || RefusedWhileWriting(ActiveBridge))
            return;
        (int row, TabLocation location) = closedTabs[^1];
        closedTabs.RemoveAt(closedTabs.Count - 1);
        if (location.OpenFile && HasGameOpen(location))
        {
            OpenFileTab(ActiveBridge, new FileTabRequest(location, Keep: true), row);
            return;
        }
        // Closing the last workspace leaves its tab on the start page.
        bool reuse = tabs.Count == 1 && !ActiveBridge.HasWorkspace && !ActiveBridge.GameLoading;
        OpenTab(location, row, reuse: reuse);
    }

    internal void OpenRecentFile(RecentFile file)
    {
        ExplorerViewModel tab = ActiveBridge;
        if (RefusedWhileWriting(tab))
            return;
        var location = new TabLocation(file.Game, file.Folder, file.Address, OpenFile: true);
        // A dictionary, a model or a text has a tab of its own, whatever this one shows, once its game is open.
        if (tab.HasWorkspace && ExplorerViewModel.KindOf(file.Name) is not null && HasGameOpen(location))
        {
            OpenFileTab(tab, new FileTabRequest(location, Keep: false));
            return;
        }
        if (tab.FilesShown && !tab.EntryOperationBusy && !tab.IsSearching
            && string.Equals(tab.GamePath, file.Game, StringComparison.OrdinalIgnoreCase)
            && string.Equals(tab.FolderPath, file.Folder, StringComparison.OrdinalIgnoreCase))
        {
            location.OpenIn(tab);
            return;
        }
        OpenTab(location, activeIndex + 1, reuse: !tab.HasWorkspace && !tab.EntryOperationBusy);
    }

    private ExplorerViewModel OpenTab(TabLocation location, int index, ExplorerViewModel? copyTreeFrom = null, bool reuse = false)
    {
        int row = reuse ? activeIndex : AddTab();
        ExplorerViewModel tab = tabs[row];
        if (index < row)
            MoveTab(row, index);
        if (!HasGameOpen(location))
        {
            // With no other tab on this game, load it behind the loading screen first.
            ActivateTab(tabs.IndexOf(tab));
            tab.LoadGameAt(location);
            return tab;
        }
        if (location.Game.Length > 0)
            tab.OpenGame(location.Game);
        if (location.OpenFile)
            ActivateTab(tabs.IndexOf(tab));
        if (location.Game.Length == 0 || tab.HasGame)
            location.OpenIn(tab);
        if (copyTreeFrom is not null)
            tab.ExpandTreeLike(copyTreeFrom);
        ActivateTab(tabs.IndexOf(tab));
        return tab;
    }

    /// <summary>
    /// Opens <paramref name="path"/> (from the game's folder) in a new tab just after <paramref name="source"/>, on its game
    /// alone, without the folder it may have open, and shows that tab.
    /// </summary>
    private void OpenInGameTab(ExplorerViewModel source, string path)
    {
        if (!source.HasGame || RefusedWhileWriting(source))
            return;
        string game = source.GamePath;
        int row = AddTab();
        ExplorerViewModel tab = tabs[row];
        int after = tabs.IndexOf(source);
        if (after >= 0 && after + 1 < tabs.Count)
            MoveTab(row, after + 1);
        tab.OpenGame(game);
        tab.GoToAddress(path);
        ActivateTab(tabs.IndexOf(tab));
    }

    /// <summary>
    /// Opens a world's model in a file's tab, from the game rather than a folder open with it. The world stays as it was
    /// in its own tab, which the model's goes back to.
    /// </summary>
    private void OpenModelInGameTab(ExplorerViewModel source, WorldFile model)
    {
        if (source.HasGame)
            OpenFileTab(source, new FileTabRequest(new TabLocation(source.GamePath, "", Path.Combine(source.GamePath, model.Path.Replace('/', '\\')), OpenFile: true), Keep: false));
    }

    /// <summary>
    /// The games a folder can be opened with: each edition whose installation is set up, with its folder, in the order
    /// the start page lists them.
    /// </summary>
    public static IReadOnlyList<(GameEditionInfo Edition, string Root)> FolderGames() =>
        [.. GameCatalog.Editions
            .Select(edition => (Edition: edition, Root: GameSettings.ConfiguredGameRootToOpen(edition.Id)))
            .Where(game => game.Root.Length > 0)];

    /// <summary>
    /// Opens <paramref name="folder"/> with the game at <paramref name="gameRoot"/> in a new tab just after the tab at
    /// <paramref name="after"/> (at the end for -1), and shows it: at once when a tab has that game loaded, else once it
    /// has loaded, behind the loading screen.
    /// </summary>
    public ExplorerViewModel OpenFolderInNewTab(string folder, string gameRoot, int after = -1) =>
        OpenTab(new TabLocation(gameRoot, folder, ""), after < 0 ? tabs.Count : after + 1);

    /// <summary>
    /// Opens each of <paramref name="folders"/> in a new tab after the tab at <paramref name="after"/> (at the end for
    /// -1), with the game at <paramref name="gameRoot"/>; with none given, with the one game set up. Returns the games
    /// to choose from instead, opening nothing, when more than one is set up and none was given: the view asks, and
    /// calls again with the answer. With no game set up, the status bar says so.
    /// </summary>
    public IReadOnlyList<(GameEditionInfo Edition, string Root)>? OpenFolders(IReadOnlyList<string> folders, string? gameRoot, int after = -1)
    {
        if (folders.Count == 0 || RefusedWhileWriting(ActiveBridge))
            return null;
        if (string.IsNullOrEmpty(gameRoot))
        {
            IReadOnlyList<(GameEditionInfo Edition, string Root)> games = FolderGames();
            if (games.Count == 0)
            {
                ActiveBridge.ShowStatus("Set up a game in Settings to open a folder with it");
                return null;
            }
            if (games.Count > 1)
                return games;
            gameRoot = games[0].Root;
        }
        foreach (string folder in folders)
            after = tabs.IndexOf(OpenFolderInNewTab(folder, gameRoot, after));
        return null;
    }

    private static bool SamePath(string left, string right) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(left)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(right)), StringComparison.OrdinalIgnoreCase);

    /// <summary>Opens and activates an empty tab; returns its index.</summary>
    public int NewTab()
    {
        int row = AddTab();
        ActivateTab(row);
        return row;
    }

    // An empty tab at the end, not shown: one that opens something at once is shown only once it has, so its start page
    // never shows (and fades out) on the way.
    private int AddTab(bool file = false)
    {
        int row = tabs.Count;
        var bridge = new ExplorerViewModel { IsFileTab = file };
        PropertyChangedEventHandler propertyChanged = (_, e) =>
        {
            if (e.PropertyName == nameof(ExplorerViewModel.TabTitle))
                WorkspaceChanged(bridge);
            else if (e.PropertyName == nameof(ExplorerViewModel.EntryOperationBusy))
                SynchronizeOperationState();
            else if (e.PropertyName == nameof(ExplorerViewModel.FileModified) && bridge.IsFileTab && !bridge.FileModified)
                DropEdits();
        };
        EventHandler<string> gameOpened = (_, path) =>
        {
            RememberGame(path);
            GamePathSettings.Refresh();
        };
        EventHandler<IReadOnlyList<string>> looseFiles = (_, paths) => PrepareLooseFileDeletion(bridge, paths);
        EventHandler<object> contentChanged = (_, target) => ContentChanged(bridge, target);
        EventHandler<string> archiveWrite = (_, rootPath) => PrepareArchiveWrite(rootPath);
        EventHandler<string> newTab = (_, path) => OpenInNewTab(bridge, path);
        EventHandler bookmarksEdited = (_, _) =>
        {
            foreach (ExplorerViewModel peer in tabs)
                if (peer != bridge)
                    peer.SyncBookmarks(bridge);
        };
        EventHandler<string> gameTab = (_, path) => OpenInGameTab(bridge, path);
        EventHandler<WorldFile> modelTab = (_, model) => OpenModelInGameTab(bridge, model);
        EventHandler<FileTabRequest> fileTab = (_, request) => OpenFileTab(bridge, request);
        EventHandler<string?> folder = (_, address) => ShowFolderOf(bridge, address);
        bridge.FileTabRequested += fileTab;
        bridge.EditsOpen = () => [.. tabs.Select(tab => tab.Edit is { } edit ? edit with { Show = () => ActivateTab(tabs.IndexOf(tab)) } : null).OfType<FileEdit>()];
        bridge.FolderRequested += folder;
        bridge.PropertyChanged += propertyChanged;
        bridge.GameOpened += gameOpened;
        bridge.LooseFilesAboutToBeDeleted += looseFiles;
        bridge.ContentChanged += contentChanged;
        bridge.ArchiveWriteRequested += archiveWrite;
        bridge.OpenInNewTabRequested += newTab;
        bridge.BookmarksEdited += bookmarksEdited;
        bridge.OpenInGameTabRequested += gameTab;
        bridge.OpenModelInTabRequested += modelTab;
        unsubscribers[bridge] = () =>
        {
            bridge.FileTabRequested -= fileTab;
            bridge.EditsOpen = null;
            bridge.FolderRequested -= folder;
            bridge.PropertyChanged -= propertyChanged;
            bridge.GameOpened -= gameOpened;
            bridge.LooseFilesAboutToBeDeleted -= looseFiles;
            bridge.ContentChanged -= contentChanged;
            bridge.ArchiveWriteRequested -= archiveWrite;
            bridge.OpenInNewTabRequested -= newTab;
            bridge.BookmarksEdited -= bookmarksEdited;
            bridge.OpenInGameTabRequested -= gameTab;
            bridge.OpenModelInTabRequested -= modelTab;
        };
        tabs.Add(bridge);
        SynchronizeOperationState();
        return row;
    }

    public void ActivateTab(int row)
    {
        if (row < 0 || row >= tabs.Count || row == activeIndex)
            return;
        int previous = activeIndex;
        activeIndex = row;
        if (previous >= 0)
            tabs[previous].TabActive = false;
        tabs[row].TabActive = true;
        RaiseActiveTabChanged();
    }

    /// <summary>Moves the tab at <paramref name="from"/> to <paramref name="to"/>; the active tab stays active.</summary>
    public void MoveTab(int from, int to)
    {
        if (from < 0 || from >= tabs.Count || to < 0 || to >= tabs.Count || from == to)
            return;
        ExplorerViewModel active = ActiveBridge;
        tabs.Move(from, to);
        int index = tabs.IndexOf(active);
        // Only the index changes; the active workspace is the same, so nothing rebinds.
        if (index != activeIndex)
        {
            activeIndex = index;
            OnPropertyChanged(nameof(ActiveIndex));
        }
    }

    /// <summary>
    /// Asked before a tab closes, with what closes it: the view asks about every file the tab has unsaved, in its
    /// texture editor and in the viewers it opened, and closes it once they are saved or let go. Unset, only the
    /// texture document is asked about.
    /// </summary>
    public Action<ExplorerViewModel, Action>? ConfirmClose { get; set; }

    /// <summary>Closes a tab once its unsaved changes are resolved.</summary>
    public void CloseTab(int row)
    {
        if (row < 0 || row >= tabs.Count)
            return;
        ExplorerViewModel bridge = tabs[row];
        // The view waits for a write under way before it closes the tab.
        if (ConfirmClose is { } confirm)
        {
            confirm(bridge, () => CloseTabCore(bridge));
            return;
        }
        if (bridge.EntryOperationBusy && !bridge.TextureViewer.Saving)
            return;
        bridge.TextureViewer.RequestDocumentChange(() => CloseTabCore(bridge));
    }

    private void CloseTabCore(ExplorerViewModel bridge)
    {
        if (!tabs.Contains(bridge) || bridge.EntryOperationBusy)
            return;
        int row = tabs.IndexOf(bridge);
        if (bridge.HasWorkspace)
        {
            if (closedTabs.Count == MaxClosedTabs)
                closedTabs.RemoveAt(0);
            closedTabs.Add((row, TabLocation.From(bridge)));
        }
        // The last tab stays, on the start page; a file's can't be that, so one that can takes its place.
        if (tabs.Count == 1 && bridge.IsFileTab)
            AddTab();
        bridge.TextureViewer.CloseDocument();
        if (tabs.Count == 1)
        {
            bridge.CloseWorkspace();
            return;
        }
        RemoveTab(bridge, row);
    }

    private void RemoveTab(ExplorerViewModel bridge, int row)
    {
        tabs.RemoveAt(row);
        bridge.TextureViewer.Shutdown();
        bridge.Provider.Close();
        if (unsubscribers.Remove(bridge, out Action? unsubscribe))
            unsubscribe();
        bridge.Release();
        SynchronizeOperationState();
        if (activeIndex > row)
            activeIndex--;
        else if (activeIndex == row)
            // From a file, back to the folder it was opened from.
            activeIndex = bridge.OpenedFrom is { } from && tabs.IndexOf(from) is var folder and >= 0
                ? folder : Math.Min(row, tabs.Count - 1);
        foreach (ExplorerViewModel tab in tabs.Where(tab => tab.OpenedFrom == bridge))
            tab.OpenedFrom = null;
        // What was changed in it goes with it, unless it was saved.
        if (bridge.IsFileTab)
            DropEdits();
        RaiseActiveTabChanged();
        bridge.TabActive = false;
        tabs[activeIndex].TabActive = true;
    }

    private void DropEdits()
    {
        foreach (ExplorerViewModel tab in tabs.ToArray())
            tab.DropEdits();
    }

    public void CloseActiveTab() => CloseTab(activeIndex);

    /// <summary>Closes every tab but the one at <paramref name="row"/>, which is shown; each asks about what it has unsaved.</summary>
    public void CloseOtherTabs(int row)
    {
        if (row < 0 || row >= tabs.Count)
            return;
        ExplorerViewModel kept = tabs[row];
        ActivateTab(row);
        CloseInTurn(Busiest([.. tabs.Where(tab => tab != kept)]));
    }

    /// <summary>Closes the tabs after the one at <paramref name="row"/>; each asks about what it has unsaved.</summary>
    public void CloseTabsToTheRight(int row)
    {
        if (row < 0 || row >= tabs.Count)
            return;
        // Shown, so the tabs closing aren't each shown in turn as the one before goes.
        if (activeIndex > row)
            ActivateTab(row);
        CloseInTurn(Busiest([.. tabs.Skip(row + 1)]));
    }

    // The tabs in the order they're closed: those loading a game or written to last, as each is waited for first.
    private static List<ExplorerViewModel> Busiest(List<ExplorerViewModel> closing) => [.. closing.OrderBy(tab => tab.EntryOperationBusy)];

    // Closes the tabs one after another, each once its unsaved changes are resolved; kept open, one stops the rest. One
    // that still can't close once waited for is left open and the rest go on. The next is asked about once the last
    // one's asking is over, since the view asks about one tab at a time.
    private void CloseInTurn(IReadOnlyList<ExplorerViewModel> closing, int next = 0)
    {
        while (next < closing.Count && !tabs.Contains(closing[next]))
            next++;
        if (next >= closing.Count)
            return;
        ExplorerViewModel bridge = closing[next];
        void Next() => Avalonia.Threading.Dispatcher.UIThread.Post(() => CloseInTurn(closing, next + 1));
        void Close()
        {
            CloseTabCore(bridge);
            Next();
        }
        if (ConfirmClose is { } confirm)
        {
            confirm(bridge, Close);
            return;
        }
        if (bridge.EntryOperationBusy && !bridge.TextureViewer.Saving)
        {
            Next();
            return;
        }
        bridge.TextureViewer.RequestDocumentChange(Close);
    }

    /// <summary>Forgets the recent games the launcher lists.</summary>
    public void ClearRecentGames()
    {
        AppSettings.SetStringList(GameSettings.RecentGameRootsKey, []);
        OnPropertyChanged(nameof(RecentGames));
    }

    private void RaiseActiveTabChanged()
    {
        foreach (string name in ActiveTabProperties)
            OnPropertyChanged(name);
    }

    private void WorkspaceChanged(ExplorerViewModel bridge)
    {
        int row = tabs.IndexOf(bridge);
        if (row >= 0 && row == activeIndex)
            RaiseActiveTabChanged();
    }

    /// <summary>
    /// Whether a tab is writing, so a new tab could open nothing until it ends: then <paramref name="asking"/>'s status bar
    /// says so, and nothing opens.
    /// </summary>
    private bool RefusedWhileWriting(ExplorerViewModel asking)
    {
        if (!tabs.Any(bridge => bridge.LocalEntryOperationBusy))
            return false;
        asking.ShowStatus("Wait for the write under way to finish, then try again");
        return true;
    }

    private void SynchronizeOperationState()
    {
        var busy = tabs.Where(bridge => bridge.LocalEntryOperationBusy).ToHashSet();
        foreach (ExplorerViewModel bridge in tabs.ToList())
            bridge.SetPeerEntryOperationBusy(busy.Count > 0 && !busy.Contains(bridge));
    }

    private void PrepareLooseFileDeletion(ExplorerViewModel source, IReadOnlyList<string> paths)
    {
        foreach (ExplorerViewModel bridge in tabs.ToList())
        {
            if (bridge != source)
                bridge.PrepareLooseFileDeletion(paths);
        }
    }

    private void PrepareArchiveWrite(string rootPath)
    {
        foreach (ExplorerViewModel bridge in tabs)
            bridge.Provider.PrepareArchiveWrite(rootPath);
    }

    private void ContentChanged(ExplorerViewModel source, object target)
    {
        foreach (ExplorerViewModel bridge in tabs.ToList())
        {
            if (bridge != source)
                bridge.RefreshExternalContent(target);
        }
    }

    private void RememberGame(string path)
    {
        var recent = RecentGamePaths().Where(item => item != path).ToList();
        recent.Insert(0, path);
        AppSettings.SetStringList(GameSettings.RecentGameRootsKey, recent.Take(MaxRecentGames));
        OnPropertyChanged(nameof(RecentGames));
    }

    private static IReadOnlyList<string> RecentGamePaths() => AppSettings.GetStringList(GameSettings.RecentGameRootsKey);
}
