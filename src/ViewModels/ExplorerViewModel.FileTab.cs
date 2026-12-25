using System.Collections.ObjectModel;
using HikariHopper.Core;
using HikariHopper.Textures;

namespace HikariHopper.ViewModels;

/// <summary>A file to show in a tab of its own; <paramref name="Keep"/> as a kept tab rather than the temporary one.</summary>
internal sealed record FileTabRequest(TabLocation File, bool Keep);

/// <summary>
/// A tab that shows a texture dictionary rather than a folder. It is an explorer tab like the others, at the file's
/// folder, so what the others do (writing to an RPF, reading it again when another tab changes it) holds for it too;
/// the view shows its <see cref="TextureViewer"/> in the files' place, with the folder's other dictionaries beside it.
/// </summary>
public sealed partial class ExplorerViewModel
{
    // Whether the folder's files are listed beside the one open: one choice for every file's tab, hidden until asked for.
    internal const string FolderListKey = "files/folderList";

    private readonly ItemCollection<EntryItem> dictionaries = [];
    private bool isTemporary;

    /// <summary>Whether the tab shows a file. Said as the tab is made, and never changes.</summary>
    public bool IsFileTab { get; internal init; }

    /// <summary>Whether the next file opened takes this tab: one only looked at, until it is kept or edited.</summary>
    public bool IsTemporary
    {
        get => isTemporary;
        internal set => SetProperty(ref isTemporary, value);
    }

    /// <summary>Whether the tab's file has changes not saved.</summary>
    public bool FileModified => IsFileTab && TextureViewer.Modified;

    /// <summary>A workspace on its Files side: what the files' own commands need.</summary>
    public bool FilesShown => HasWorkspace && !InWorld && !IsFileTab;

    /// <summary>The texture dictionaries of the folder shown, for the list beside a file's textures.</summary>
    public ObservableCollection<EntryItem> FolderDictionaries => dictionaries;

    /// <summary>The tab a file tab was opened from, which its way back to the folder shows.</summary>
    internal ExplorerViewModel? OpenedFrom { get; set; }

    /// <summary>A file should be shown in a tab of its own. With nobody listening, it opens over this one.</summary>
    internal event EventHandler<FileTabRequest>? FileTabRequested;

    /// <summary>The way back to the folder: as its tab was left, or, with a path, there.</summary>
    internal event EventHandler<string?>? FolderRequested;

    /// <summary>The file the tab shows, as the path a tab goes to.</summary>
    internal TabLocation FileLocation
    {
        get
        {
            RecentFile file = RecentSource(TextureViewer.SourcePath);
            return new TabLocation(GamePath, FolderPath, file.Address, OpenFile: true);
        }
    }

    /// <summary>The full path of the file shown, running through RPFs as if they were folders; "" with none.</summary>
    public string FilePath => IsFileTab && TextureViewer.SourcePath.Length > 0 ? FileLocation.Address : "";

    /// <summary>Whether the file shown is in the folder the tab is at: not once it is saved as another elsewhere.</summary>
    public bool FileInFolder => FilePath.Length > 0
        && string.Equals(Path.GetDirectoryName(FilePath), Path.GetDirectoryName(PathOf(TextureViewer.SourceName)), StringComparison.OrdinalIgnoreCase);

    // The full path of a file of the folder shown.
    private string PathOf(string name)
    {
        string root = ArchiveIsRoot ? Path.GetDirectoryName(Provider.ArchivePath) ?? "" : Provider.LoosePath;
        return Path.Combine(root, AddressText, name);
    }

    /// <summary>The path of the folder <paramref name="depth"/> segments down <see cref="NavigationPathSegments"/>, for <see cref="ShowFolder"/>.</summary>
    internal string FolderAddress(int depth) => string.Join('\\',
        (ArchiveIsRoot ? [Path.GetFileName(Provider.ArchivePath)] : Array.Empty<string>()).Concat(NavigationPathSegments.Take(depth).Select(part => part.Label)));

    /// <summary>Goes to the folder of <paramref name="file"/> and opens it; false when it can't be shown.</summary>
    internal bool ShowFile(TabLocation file)
    {
        string name = Path.GetFileName(file.Address);
        if (!string.Equals(PathOf(name), file.Address, StringComparison.OrdinalIgnoreCase) && !GoToAddress(file.Address))
            return false;
        EntryRecord? entry = entries.FirstOrDefault(item => !item.Record.IsDirectory
            && string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase))?.Record;
        if (entry is null)
        {
            SetStatus($"Not found: {name}");
            return false;
        }
        SelectEntriesByName([entry.Name]);
        return OpenTextureDictionary(entry);
    }

    /// <summary>Opens a dictionary of the list beside the textures, in the temporary tab or, with <paramref name="keep"/>, a kept one.</summary>
    public void OpenFolderDictionary(string name, bool keep = false)
    {
        if (!EntryOperationBusy)
            RequestFileTab(PathOf(name), keep);
    }

    /// <summary>The folder's next dictionary, or with -1 the one before; at the end, the first again.</summary>
    public void StepFolderDictionary(int step)
    {
        if (dictionaries.Count == 0)
            return;
        int at = dictionaries.ToList().FindIndex(item => string.Equals(item.Name, TextureViewer.SourceName, StringComparison.OrdinalIgnoreCase));
        int next = at < 0 ? 0 : (at + step + dictionaries.Count) % dictionaries.Count;
        if (next != at)
            OpenFolderDictionary(dictionaries[next].Name);
    }

    /// <summary>Back to the folder: as its tab was left, or at <paramref name="address"/>.</summary>
    public void ShowFolder(string? address = null) => FolderRequested?.Invoke(this, address);

    // Whether a tab of its own was asked for: false when nobody listens.
    private bool RequestFileTab(string address, bool keep = false, string? folder = null)
    {
        if (FileTabRequested is not { } request)
            return false;
        request(this, new FileTabRequest(new TabLocation(GamePath, folder ?? FolderPath, address, OpenFile: true), keep));
        return true;
    }

    // The list keeps its rows, and its place, while the folder's dictionaries are the same.
    private void RefreshFolderDictionaries()
    {
        if (!IsFileTab)
            return;
        List<EntryItem> found = [.. entries.Where(item => !item.Record.IsDirectory && TextureDictionaryFormat.IsDictionary(item.Name))];
        if (!found.Select(item => item.Name).SequenceEqual(dictionaries.Select(item => item.Name)))
            dictionaries.ResetItems(found);
    }

    private void OnFileTabTextures(string? property)
    {
        if (!IsFileTab)
            return;
        bool all = string.IsNullOrEmpty(property);
        if (all || property == nameof(TextureViewerViewModel.Modified))
        {
            // Edited, it is worth keeping.
            if (TextureViewer.Modified)
                IsTemporary = false;
            OnPropertyChanged(nameof(FileModified));
        }
        // Read, there is nothing more to say about it.
        if (property == nameof(TextureViewerViewModel.HasDocument) && TextureViewer.HasDocument && status == $"Opening {TextureViewer.SourceName}")
            SetStatus("");
        if (all || property is nameof(TextureViewerViewModel.SourceName) or nameof(TextureViewerViewModel.SourcePath))
        {
            OnPropertyChanged(nameof(TabTitle));
            OnPropertyChanged(nameof(FilePath));
        }
    }
}
