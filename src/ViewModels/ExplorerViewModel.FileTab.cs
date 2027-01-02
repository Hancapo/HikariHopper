using System.Collections.ObjectModel;
using HikariHopper.Core;
using HikariHopper.Textures;

namespace HikariHopper.ViewModels;

/// <summary>A file to show in a tab of its own; <paramref name="Keep"/> as a kept tab rather than the temporary one.</summary>
internal sealed record FileTabRequest(TabLocation File, bool Keep)
{
    /// <summary>Set when the file couldn't be shown: gone, too large, or not what its name says.</summary>
    public bool Unreadable { get; set; }

    /// <summary>The texture to pick in it, for a texture dictionary; empty for none.</summary>
    public string Texture { get; init; } = "";
}

/// <summary>A file changed in its tab and not saved.</summary>
/// <param name="Source">Its path, as its viewer saves to it: an RPF's entry after "::".</param>
/// <param name="Change">Which change it's at: another after each.</param>
/// <param name="Write">Its bytes as it's now; null when it can't be written.</param>
/// <param name="Save">Saves it as its own tab does; whether it is.</param>
internal sealed record FileEdit(string Source, object Change, Func<Task<byte[]?>> Write, Func<Task<bool>> Save)
{
    /// <summary>Shows its tab.</summary>
    public Action Show { get; init; } = () => { };
}

/// <summary>The kinds of file a tab shows, in the order the list beside it offers them.</summary>
public enum TabFileKind
{
    /// <summary>A drawable, a collision or a navmesh.</summary>
    Model,
    /// <summary>A texture dictionary.</summary>
    Textures,
    /// <summary>A text file.</summary>
    Text,
    /// <summary>A dictionary of animation clips.</summary>
    Animation,
}

/// <summary>
/// A tab that shows a file, a texture dictionary, a model, a text or animations, rather than a folder. It is an explorer tab like the others,
/// at the file's folder, so what the others do (writing to an RPF, reading it again when another tab changes it) holds
/// for it too; the view shows the file in the files' place, with the folder's others of its kind beside it.
/// </summary>
public sealed partial class ExplorerViewModel
{
    // Whether the folder's files are listed beside the one open: one choice for every file's tab, hidden until asked for.
    internal const string FolderListKey = "files/folderList";

    private readonly ItemCollection<EntryItem> folderFiles = [];
    private TabFileKind listedKind = TabFileKind.Textures;
    private TabFileKind shownKind = TabFileKind.Textures;
    // The model or text shown, as opened or last saved as; none while the tab shows textures, whose editor knows.
    private string viewedName = "", viewedSource = "";
    private bool viewedModified;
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
    public bool FileModified => IsFileTab && (IsTextureTab ? TextureViewer.Modified : viewedModified);

    /// <summary>Whether the file the tab shows is a model (a drawable, a collision or a navmesh).</summary>
    public bool IsModelTab => IsFileTab && shownKind == TabFileKind.Model;

    /// <summary>Whether the file the tab shows is a text.</summary>
    public bool IsTextTab => IsFileTab && shownKind == TabFileKind.Text;

    /// <summary>Whether the file the tab shows is a texture dictionary.</summary>
    public bool IsTextureTab => IsFileTab && shownKind == TabFileKind.Textures;

    /// <summary>Whether the file the tab shows is a dictionary of animation clips.</summary>
    public bool IsAnimationTab => IsFileTab && shownKind == TabFileKind.Animation;

    /// <summary>Whether the file has a viewer of its own, whose commands the window's menus hold: a model or a text.</summary>
    public bool HasViewer => IsModelTab || IsTextTab;

    /// <summary>Whether the tab shows a 3D view, a native window over which nothing the main window draws can be seen.</summary>
    public bool Shows3D => InWorld || IsModelTab || IsAnimationTab;

    /// <summary>The name of the file shown, "" with none.</summary>
    public string FileName => !IsFileTab ? "" : IsTextureTab ? TextureViewer.SourceName : viewedName;

    /// <summary>What's changed in the tab's file and not saved; null while nothing is.</summary>
    internal FileEdit? Edit => !FileModified || FileSource.Length == 0 ? null : IsTextureTab ? TextureViewer.Edit is { } textures ? textures with { Source = WholeSource } : null
        : IsModelTab && ViewerEdit?.Invoke() is { } own ? new FileEdit(WholeSource, own.Change, own.Write, own.Save) : null;

    /// <summary>What's changed in the model its viewer shows; null once that is closed.</summary>
    internal Func<(object Change, Func<Task<byte[]?>> Write, Func<Task<bool>> Save)?>? ViewerEdit { get; set; }

    /// <summary>Where saving the textures or the model shown goes, when they're the game's and a project is open (<see cref="MapEdits.CopyOf"/>).</summary>
    internal ProjectCopy? CopyToProject => IsTextureTab || IsModelTab ? MapEdits.CopyOf(WholeSource) : null;

    /// <summary>What's changed and not saved in every tab beside this one.</summary>
    internal Func<IReadOnlyList<FileEdit>>? EditsOpen { get; set; }

    /// <summary>A file's tab closed, or saved what was changed in it, which is no longer in <see cref="EditsOpen"/>.</summary>
    internal event Action? EditsDropped;

    internal void DropEdits() => EditsDropped?.Invoke();

    private string FileSource => IsTextureTab ? TextureViewer.SourcePath : viewedSource;

    // One in an archive of the game's is named from the game's folder.
    private string WholeSource => FileSource is { Length: > 0 } source ? Path.Combine(GamePath, source) : "";

    /// <summary>A workspace on its Files side: what the files' own commands need.</summary>
    public bool FilesShown => HasWorkspace && !InWorld && !IsFileTab;

    /// <summary>Whether the Edit menu has the files' items: not over a world, nor on a file's own tab.</summary>
    public bool FileItemsShown => !InWorld && !IsFileTab;

    /// <summary>The folder's files of the kind listed (<see cref="ListedKind"/>), for the list beside the file shown.</summary>
    public ObservableCollection<EntryItem> FolderFiles => folderFiles;

    /// <summary>Which of the folder's files the list beside the one shown has: those of its kind, until switched.</summary>
    public TabFileKind ListedKind
    {
        get => listedKind;
        set
        {
            if (SetProperty(ref listedKind, value))
                RefreshFolderFiles();
        }
    }

    /// <summary>The kinds the folder has files of, to switch the list between.</summary>
    public IReadOnlyList<TabFileKind> FolderKinds { get; private set; } = [];

    /// <summary>The kind of file a tab of its own shows a file as, by its name; none for one that has none.</summary>
    internal static TabFileKind? KindOf(string name) =>
        TextureDictionaryFormat.IsDictionary(name) ? TabFileKind.Textures
        : TextDocument.IsTextName(name) ? TabFileKind.Text
        : IsModelName(name) ? TabFileKind.Model
        : IsAnimationName(name) ? TabFileKind.Animation
        : null;

    private static TabFileKind? KindOf(EntryItem item) => item.Record.IsDirectory ? null : KindOf(item.Name);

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
            RecentFile file = RecentSource(FileSource);
            return new TabLocation(GamePath, FolderPath, file.Address, OpenFile: true);
        }
    }

    /// <summary>The full path of the file shown, running through RPFs as if they were folders; "" with none.</summary>
    public string FilePath => IsFileTab && FileSource.Length > 0 ? FileLocation.Address : "";

    /// <summary>Whether the file shown is in the folder the tab is at: not once it is saved as another elsewhere.</summary>
    public bool FileInFolder => FilePath.Length > 0
        && string.Equals(Path.GetDirectoryName(FilePath), Path.GetDirectoryName(PathOf(FileName)), StringComparison.OrdinalIgnoreCase);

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
        switch (KindOf(entry.Name))
        {
            case TabFileKind.Model:
                return OpenModelFile(entry);
            case TabFileKind.Text:
                return OpenTextFile(entry);
            case TabFileKind.Animation:
                return OpenAnimationFile(entry);
        }
        if (!OpenTextureDictionary(entry))
            return false;
        FileShown(TakeTab(TabFileKind.Textures));
        OnFileTabTextures(nameof(TextureViewerViewModel.HasDocument));
        return true;
    }

    /// <summary>Opens a file of the list beside the one shown, in the temporary tab or, with <paramref name="keep"/>, a kept one.</summary>
    public void OpenFolderFile(string name, bool keep = false)
    {
        if (!EntryOperationBusy)
            RequestFileTab(PathOf(name), keep);
    }

    /// <summary>The texture dictionaries of the project open for the game the tab's file is opened in.</summary>
    internal IReadOnlyList<string> ProjectDictionaries => OwnProject is { } project
        ? [.. project.Files.Where(file => file.Kind == ProjectFileKind.Textures && !project.IsElsewhere(file.Path)).Select(file => file.Path)] : [];

    private Project? OwnProject => GamePath.Length == 0 ? null : MapEdits.All.FirstOrDefault(edits => SameFolder(edits.Root, GamePath))?.Project;

    private static bool SameFolder(string a, string b) => a.Length > 0 && string.Equals(a, Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Opens a texture dictionary in a tab of its own beside this one, which stays, with a texture of it picked. What
    /// stopped it; null once it's open.
    /// </summary>
    internal string? OpenTexture(string dictionary, string texture)
    {
        IsTemporary = false;
        // In the folder it's found in: the tab's, the game's own, or the project's.
        string folder = Within(FolderPath) ? FolderPath : Within(GamePath) ? "" : OwnProject is { } project && Within(project.Folder) ? project.Folder : FolderPath;
        var request = new FileTabRequest(new TabLocation(GamePath, folder, dictionary, OpenFile: true), Keep: false) { Texture = texture };
        FileTabRequested?.Invoke(this, request);
        return request.Unreadable ? Status : null;

        bool Within(string root) => root.Length > 0 && dictionary.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The folder's next file of the kind shown, or with -1 the one before; at the end, the first again.</summary>
    public void StepFolderFile(int step)
    {
        List<EntryItem> files = [.. entries.Where(item => KindOf(item) == shownKind)];
        if (files.Count == 0)
            return;
        int at = files.FindIndex(item => string.Equals(item.Name, FileName, StringComparison.OrdinalIgnoreCase));
        if (at < 0)
            at = step > 0 ? -1 : 0;
        // Past those that can't be shown: a folder has binary files with a text's name (.meta).
        for (int next = (at + step + files.Count) % files.Count, tries = files.Count; next != at && tries > 0; next = (next + step + files.Count) % files.Count, tries--)
        {
            if (EntryOperationBusy || AskForFileTab(PathOf(files[next].Name)) is not { Unreadable: true })
                return;
        }
    }

    /// <summary>Back to the folder: as its tab was left, or at <paramref name="address"/>.</summary>
    public void ShowFolder(string? address = null) => FolderRequested?.Invoke(this, address);

    // Whether a tab of its own was asked for: false when nobody listens.
    private bool RequestFileTab(string address, bool keep = false, string? folder = null) => AskForFileTab(address, keep, folder) is not null;

    private FileTabRequest? AskForFileTab(string address, bool keep = false, string? folder = null)
    {
        if (FileTabRequested is not { } listeners)
            return null;
        var request = new FileTabRequest(new TabLocation(GamePath, folder ?? FolderPath, address, OpenFile: true), keep);
        listeners(this, request);
        return request;
    }

    // ---- The file shown ----

    /// <summary>The tab shows no file of this kind any more: its page can go.</summary>
    internal event EventHandler<TabFileKind>? KindLeft;

    // A file takes the tab, before its view is made: a model or a text by its name and where it is, textures by what
    // their editor has. The kind of the one before, for FileShown.
    private TabFileKind TakeTab(TabFileKind kind, string name = "", string source = "")
    {
        TabFileKind before = shownKind;
        (shownKind, viewedName, viewedSource, viewedModified) = (kind, name, source, false);
        if (kind != TabFileKind.Textures && TextureViewer.HasDocument)
            TextureViewer.CloseDocument();
        return before;
    }

    // The file's view is made, and can be shown; that of the one before goes, when it was of another kind.
    private void FileShown(TabFileKind before)
    {
        ListedKind = shownKind;
        RaiseFileShown();
        if (before != shownKind)
            KindLeft?.Invoke(this, before);
    }

    private void RaiseFileShown()
    {
        OnPropertyChanged(nameof(IsModelTab));
        OnPropertyChanged(nameof(IsTextTab));
        OnPropertyChanged(nameof(IsTextureTab));
        OnPropertyChanged(nameof(IsAnimationTab));
        OnPropertyChanged(nameof(HasViewer));
        OnPropertyChanged(nameof(Shows3D));
        OnPropertyChanged(nameof(TabTitle));
        OnPropertyChanged(nameof(FilePath));
        OnPropertyChanged(nameof(FileModified));
    }

    /// <summary>The file's viewer says whether it has changes not saved: with any, the tab is worth keeping.</summary>
    internal void SetFileModified(bool modified)
    {
        if (!HasViewer || modified == viewedModified)
            return;
        viewedModified = modified;
        if (modified)
            IsTemporary = false;
        OnPropertyChanged(nameof(FileModified));
    }

    /// <summary>The file was saved by its viewer as another, which the tab shows from now on.</summary>
    internal void FileSavedAs(string path)
    {
        if (!HasViewer)
            return;
        (viewedName, viewedSource) = (Path.GetFileName(path), path);
        RaiseFileShown();
    }

    // The list keeps its rows, and its place, while the folder's files are the same.
    private void RefreshFolderFiles()
    {
        if (!IsFileTab)
            return;
        List<EntryItem> found = [.. entries.Where(item => KindOf(item) == listedKind)];
        if (!found.Select(item => item.Name).SequenceEqual(folderFiles.Select(item => item.Name)))
            folderFiles.ResetItems(found);
        TabFileKind[] kinds = [.. Enum.GetValues<TabFileKind>().Intersect(entries.Select(KindOf).OfType<TabFileKind>())];
        if (!kinds.SequenceEqual(FolderKinds))
            FolderKinds = kinds;
        OnPropertyChanged(nameof(FolderKinds));
    }

    private void OnFileTabTextures(string? property)
    {
        if (!IsTextureTab)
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
