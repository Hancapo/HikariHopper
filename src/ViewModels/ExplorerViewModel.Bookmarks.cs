using HikariHopper.Core;

namespace HikariHopper.ViewModels;

internal sealed record ExplorerBookmark(string Address, string Label)
{
    public string Icon => ArchiveFormat.IsArchive(Address) ? "package" : "folder";
}

public sealed partial class ExplorerViewModel
{
    private string bookmarkKey = "";
    private IReadOnlyList<ExplorerBookmark> bookmarks = [];

    internal IReadOnlyList<ExplorerBookmark> Bookmarks => bookmarks;
    internal event EventHandler? BookmarksEdited;
    internal bool CanBookmark => HasWorkspace && !InWorld && !IsSearching && AddressText.Length > 0 && !EntryOperationBusy;
    internal bool IsBookmarked(string address) =>
        bookmarks.Any(item => string.Equals(item.Address, address, StringComparison.OrdinalIgnoreCase));

    // AddressText is relative to the loose root, or starts with the standalone archive's name.
    // Use that root as part of the settings value name so identical paths in other installs stay separate.
    private void LoadBookmarks()
    {
        string root = ArchiveIsRoot ? Provider.ArchivePath : Provider.LoosePath;
        string scope = $"{GameEditionId}|{Path.TrimEndingDirectorySeparator(GamePath)}|{Path.TrimEndingDirectorySeparator(root)}";
        string key = HasWorkspace && root.Length > 0 ? "bookmarks/" + scope.Replace('/', '\\') : "";
        if (string.Equals(key, bookmarkKey, StringComparison.OrdinalIgnoreCase))
            return;
        bookmarkKey = key;
        var loaded = new List<ExplorerBookmark>();
        if (key.Length > 0)
        {
            foreach (string value in AppSettings.GetStringList(key))
            {
                int split = value.IndexOf('\t');
                if (split <= 0 || split == value.Length - 1)
                    continue;
                string address = value[..split];
                if (ValidBookmarkAddress(address))
                    loaded.Add(new ExplorerBookmark(address, value[(split + 1)..]));
            }
        }
        SetProperty(ref bookmarks, loaded, nameof(Bookmarks));
    }

    private static bool ValidBookmarkAddress(string address) =>
        address.Length > 0 && !Path.IsPathRooted(address) && !address.Contains(':') && !address.Any(char.IsControl)
        && !address.Split('\\', '/').Contains("..");

    internal void SyncBookmarks(ExplorerViewModel source)
    {
        if (string.Equals(bookmarkKey, source.bookmarkKey, StringComparison.OrdinalIgnoreCase))
            SetProperty(ref bookmarks, source.Bookmarks, nameof(Bookmarks));
    }

    private void SaveBookmarks(List<ExplorerBookmark> updated, string message)
    {
        try
        {
            if (updated.Count == 0)
                AppSettings.Remove(bookmarkKey);
            else
                AppSettings.SetStringList(bookmarkKey, updated.Select(b => $"{b.Address}\t{b.Label}"));
        }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            SetStatus($"Could not save bookmarks: {error.Message}");
            return;
        }
        SetProperty(ref bookmarks, updated, nameof(Bookmarks));
        BookmarksEdited?.Invoke(this, EventArgs.Empty);
        SetStatus(message);
    }

    internal void ToggleBookmark(string address)
    {
        if (bookmarkKey.Length == 0 || !ValidBookmarkAddress(address) || InWorld)
            return;
        List<ExplorerBookmark> updated = [.. bookmarks];
        int index = updated.FindIndex(b => string.Equals(b.Address, address, StringComparison.OrdinalIgnoreCase));
        if (index >= 0)
        {
            string label = updated[index].Label;
            updated.RemoveAt(index);
            SaveBookmarks(updated, $"Removed bookmark · {label}");
        }
        else
        {
            string label = Path.GetFileName(address);
            updated.Add(new ExplorerBookmark(address, label));
            SaveBookmarks(updated, $"Bookmarked · {label}");
        }
    }

    internal void RenameBookmark(ExplorerBookmark bookmark, string name)
    {
        string label = name.Trim();
        List<ExplorerBookmark> updated = [.. bookmarks];
        int index = updated.IndexOf(bookmark);
        if (index < 0 || label.Length == 0 || label == bookmark.Label || label.Any(char.IsControl))
            return;
        updated[index] = bookmark with { Label = label };
        SaveBookmarks(updated, $"Renamed bookmark · {label}");
    }

    internal void OpenLocation(string address, bool newTab = false)
    {
        if (EntryOperationBusy || InWorld || address.Length == 0)
            return;
        // A game file could have the same name as an archive opened from outside it.
        if (ArchiveIsRoot)
            address = Path.Combine(Path.GetDirectoryName(Provider.ArchivePath)!, address);
        if (newTab)
            OpenInNewTabRequested?.Invoke(this, address);
        else
            GoToAddress(address);
    }

    internal string TreeAddress(string key)
    {
        if (key.StartsWith("game://", StringComparison.Ordinal))
            return key["game://".Length..].Replace('/', '\\');
        if (key.StartsWith("rpf://", StringComparison.Ordinal))
            return key["rpf://".Length..].Replace('/', '\\');
        string path = ArchiveKeyPath(key, key.StartsWith("nested://", StringComparison.Ordinal) ? "nested" : "archive");
        return path.Length > 0 ? ArchiveAddress(path) : "";
    }

    internal string SelectedLocation
    {
        get
        {
            if (IsSearching || SelectionCount != 1 || EntryAt(SelectedIndex) is not { } entry
                || !(entry.IsDirectory || ArchiveFormat.IsArchive(entry.Name)))
                return "";
            return InArchive ? ArchiveAddress(entry.Path) : entry.Path.Replace('/', '\\');
        }
    }
}
