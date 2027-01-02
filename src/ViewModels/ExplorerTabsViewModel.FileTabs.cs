namespace HikariHopper.ViewModels;

/// <summary>
/// The tabs that show a file. A file opened is shown in the temporary tab, which the next one takes; editing it, or
/// double-clicking its tab, keeps it, and the next file has a temporary tab of its own. A file open already is shown
/// where it is.
/// </summary>
public sealed partial class ExplorerTabsViewModel
{
    /// <summary>The tab that opens a game or an archive in its place: the active one, or a new one from a file's.</summary>
    internal ExplorerViewModel TabToOpenIn()
    {
        if (ActiveBridge.IsFileTab)
            NewTab();
        return ActiveBridge;
    }

    /// <summary>File › Open › Archive…: one picked, then opened in the active tab, or in a new one from a file's.</summary>
    internal Task OpenArchiveDialog() => ActiveBridge.OpenArchiveDialog(TabToOpenIn);

    /// <summary>Keeps the tab at <paramref name="row"/>: files opened from now on leave it as it is.</summary>
    public void KeepTab(int row)
    {
        if (row >= 0 && row < tabs.Count)
            tabs[row].IsTemporary = false;
    }

    private bool HasGameOpen(TabLocation location) =>
        location.Game.Length == 0 || tabs.Any(other => other.HasGame && SamePath(other.GamePath, location.Game));

    private void OpenFileTab(ExplorerViewModel source, FileTabRequest request, int? at = null)
    {
        TabLocation file = request.File;
        if (tabs.FirstOrDefault(tab => tab.IsFileTab && Shows(tab, file)) is { } open)
        {
            if (request.Keep)
                open.IsTemporary = false;
            open.TextureViewer.SelectNamed(request.Texture);
            ActivateTab(tabs.IndexOf(open));
            return;
        }
        if (RefusedWhileWriting(source))
            return;
        ExplorerViewModel folder = source.IsFileTab ? source.OpenedFrom ?? source : source;
        ExplorerViewModel? tab = tabs.FirstOrDefault(tab => tab.IsTemporary);
        // One still working (an extract) isn't taken from under its work: it stays, and the file has a tab of its own.
        if (tab is { TextureViewer.OperationBusy: true })
        {
            tab.IsTemporary = false;
            tab = null;
        }
        bool made = tab is null || !SameRoot(tab, file);
        ExplorerViewModel? replaced = made ? tab : null;
        if (made)
        {
            tab = tabs[AddTab(file: true)];
            tab.IsTemporary = true;
            if (file.Game.Length > 0)
                tab.OpenGame(file.Game);
            if (file.Folder.Length > 0)
                tab.OpenFolder(file.Folder);
        }
        if (!tab!.ShowFile(file))
        {
            request.Unreadable = true;
            // Said where the file was opened from: the tab made for it goes, one that showed another file still does.
            string reason = tab.Status;
            if (made)
                Discard(tab);
            source.ShowStatus(reason);
            return;
        }
        tab.TextureViewer.SelectNamed(request.Texture);
        if (request.Keep)
            tab.IsTemporary = false;
        tab.OpenedFrom = folder.IsFileTab ? null : folder;
        if (made)
            MoveTab(tabs.IndexOf(tab), Math.Clamp(at ?? (replaced is null ? PlaceFor(source, tab) : tabs.IndexOf(replaced)), 0, tabs.Count - 1));
        ActivateTab(tabs.IndexOf(tab));
        if (replaced is not null)
            Discard(replaced);
    }

    // After the tab it is opened from; from a folder, after the files it already has open beside it.
    private int PlaceFor(ExplorerViewModel source, ExplorerViewModel tab)
    {
        int place = tabs.IndexOf(source) + 1;
        while (!source.IsFileTab && place < tabs.Count && tabs[place] != tab && tabs[place].OpenedFrom == source)
            place++;
        return place;
    }

    private static bool Shows(ExplorerViewModel tab, TabLocation file) =>
        string.Equals(tab.FilePath, file.Address, StringComparison.OrdinalIgnoreCase);

    private static bool SameRoot(ExplorerViewModel tab, TabLocation file) =>
        string.Equals(tab.GamePath, file.Game, StringComparison.OrdinalIgnoreCase)
        && string.Equals(tab.FolderPath, file.Folder, StringComparison.OrdinalIgnoreCase);

    // A file's tab with nothing to ask about, gone without a trace.
    private void Discard(ExplorerViewModel tab)
    {
        if (tabs.IndexOf(tab) is not (var row and >= 0))
            return;
        RemoveTab(tab, row);
    }

    /// <summary>
    /// The way back from a file to its folder: the tab it was opened from, as it was left, or at
    /// <paramref name="address"/>; with that one closed, another on the same files, or a new one there.
    /// </summary>
    private void ShowFolderOf(ExplorerViewModel tab, string? address)
    {
        TabLocation file = tab.FileLocation;
        // One on other files (a folder open with the game, whose world a model was opened from) can only be gone back to.
        ExplorerViewModel? folder = tab.OpenedFrom is { } from && tabs.Contains(from) && from.HasWorkspace
            && (address is null || SameRoot(from, file)) ? from
            : tabs.FirstOrDefault(other => !other.IsFileTab && other.HasWorkspace && SameRoot(other, file));
        if (folder is null)
        {
            if (!RefusedWhileWriting(tab))
                tab.OpenedFrom = OpenTab(new TabLocation(file.Game, file.Folder, tab.LocationAddress(address ?? tab.AddressText)), tabs.IndexOf(tab));
            return;
        }
        ActivateTab(tabs.IndexOf(folder));
        if (address is null)
            return;
        folder.ShowFiles();
        if (address.Length > 0)
            folder.GoToAddress(tab.LocationAddress(address));
        else
            folder.NavigateTree("game://.");
    }
}
