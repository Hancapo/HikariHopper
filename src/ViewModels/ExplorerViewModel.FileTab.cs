using System.Collections.ObjectModel;
using HikariHopper.Core;
using HikariHopper.Textures;

namespace HikariHopper.ViewModels;

/// <summary>A file to show in a tab of its own; <paramref name="Keep"/> as a kept tab rather than the temporary one.</summary>
internal sealed record FileTabRequest(TabLocation File, bool Keep);

/// <summary>
/// A tab that shows a file, a texture dictionary or a model, rather than a folder. It is an explorer tab like the others,
/// at the file's folder, so what the others do (writing to an RPF, reading it again when another tab changes it) holds
/// for it too; the view shows the file in the files' place, with the folder's others of its kind beside it.
/// </summary>
public sealed partial class ExplorerViewModel
{
    // Whether the folder's files are listed beside the one open: one choice for every file's tab, hidden until asked for.
    internal const string FolderListKey = "files/folderList";

    private readonly ItemCollection<EntryItem> folderFiles = [];
    private bool listsModels;
    // The model shown, as opened or last saved as; none while the tab shows textures.
    private string modelName = "", modelSource = "";
    private bool modelModified;
    private TextureViewerViewModel? modelTextures;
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
    public bool FileModified => IsFileTab && (IsModelTab ? modelModified : TextureViewer.Modified);

    /// <summary>Whether the file the tab shows is a model (a drawable, a collision or a navmesh).</summary>
    public bool IsModelTab => modelName.Length > 0;

    /// <summary>Whether the file the tab shows is a texture dictionary.</summary>
    public bool IsTextureTab => IsFileTab && !IsModelTab;

    /// <summary>Whether the tab shows a 3D view, a native window over which nothing the main window draws can be seen.</summary>
    public bool Shows3D => InWorld || IsModelTab;

    /// <summary>The name of the file shown, "" with none.</summary>
    public string FileName => !IsFileTab ? "" : IsModelTab ? modelName : TextureViewer.SourceName;

    private string FileSource => IsModelTab ? modelSource : TextureViewer.SourcePath;

    /// <summary>A workspace on its Files side: what the files' own commands need.</summary>
    public bool FilesShown => HasWorkspace && !InWorld && !IsFileTab;

    /// <summary>The folder's files of the kind listed (<see cref="ListsModels"/>), for the list beside the file shown.</summary>
    public ObservableCollection<EntryItem> FolderFiles => folderFiles;

    /// <summary>Whether the list beside the file has the folder's models or its textures: the kind shown, until switched.</summary>
    public bool ListsModels
    {
        get => listsModels;
        set
        {
            if (SetProperty(ref listsModels, value))
                RefreshFolderFiles();
        }
    }

    /// <summary>Whether the folder has both models and texture dictionaries, to switch the list between.</summary>
    public bool FolderHasBothKinds => entries.Any(item => IsOfKind(item, model: true)) && entries.Any(item => IsOfKind(item, model: false));

    private static bool IsOfKind(EntryItem item, bool model) => !item.Record.IsDirectory
        && (model ? IsModelName(item.Name) : TextureDictionaryFormat.IsDictionary(item.Name));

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
        if (IsModelName(entry.Name))
            return OpenModelFile(entry);
        if (!OpenTextureDictionary(entry))
            return false;
        LeaveModel();
        ListsModels = false;
        OnFileTabTextures(nameof(TextureViewerViewModel.HasDocument));
        return true;
    }

    /// <summary>Opens a file of the list beside the one shown, in the temporary tab or, with <paramref name="keep"/>, a kept one.</summary>
    public void OpenFolderFile(string name, bool keep = false)
    {
        if (!EntryOperationBusy)
            RequestFileTab(PathOf(name), keep);
    }

    /// <summary>The folder's next file of the kind shown, or with -1 the one before; at the end, the first again.</summary>
    public void StepFolderFile(int step)
    {
        List<EntryItem> files = [.. entries.Where(item => IsOfKind(item, IsModelTab))];
        if (files.Count == 0)
            return;
        int at = files.FindIndex(item => string.Equals(item.Name, FileName, StringComparison.OrdinalIgnoreCase));
        int next = at < 0 ? 0 : (at + step + files.Count) % files.Count;
        if (next != at)
            OpenFolderFile(files[next].Name);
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

    // ---- A model's tab ----

    /// <summary>
    /// The texture editor over a model's tab, for the textures the model embeds: one of its own, as the tab's is the
    /// page of a dictionary. A folder's tab has the one.
    /// </summary>
    internal TextureViewerViewModel ModelTextures
    {
        get
        {
            if (!IsFileTab)
                return TextureViewer;
            if (modelTextures is null)
            {
                modelTextures = new TextureViewerViewModel();
                modelTextures.OpenDeclined += (_, message) => SetStatus(message);
                ModelTexturesMade?.Invoke(this, modelTextures);
            }
            return modelTextures;
        }
    }

    /// <summary>The same, when it has been needed; none otherwise.</summary>
    internal TextureViewerViewModel? ModelTexturesOpen => IsFileTab ? modelTextures : null;

    /// <summary>The editor for the model's textures is needed, over the tab.</summary>
    internal event EventHandler<TextureViewerViewModel>? ModelTexturesMade;

    /// <summary>The tab shows no model any more: its view can go.</summary>
    internal event EventHandler? ModelLeft;

    // The model takes the tab, from textures or another model; before its view is made.
    private void TakeModel(string name, string source)
    {
        (modelName, modelSource, modelModified) = (name, source, false);
        modelTextures?.CloseDocument();
        if (TextureViewer.HasDocument)
            TextureViewer.CloseDocument();
    }

    private void LeaveModel()
    {
        if (!IsModelTab)
            return;
        (modelName, modelSource, modelModified) = ("", "", false);
        modelTextures?.CloseDocument();
        RaiseFileShown();
        ModelLeft?.Invoke(this, EventArgs.Empty);
    }

    private void RaiseFileShown()
    {
        OnPropertyChanged(nameof(IsModelTab));
        OnPropertyChanged(nameof(IsTextureTab));
        OnPropertyChanged(nameof(Shows3D));
        OnPropertyChanged(nameof(TabTitle));
        OnPropertyChanged(nameof(FilePath));
        OnPropertyChanged(nameof(FileModified));
    }

    /// <summary>The model's view says whether it has changes not saved: with any, the tab is worth keeping.</summary>
    internal void SetModelModified(bool modified)
    {
        if (!IsModelTab || modified == modelModified)
            return;
        modelModified = modified;
        if (modified)
            IsTemporary = false;
        OnPropertyChanged(nameof(FileModified));
    }

    /// <summary>The model was saved as another file, which the tab shows from now on.</summary>
    internal void ModelSavedAs(string path)
    {
        if (!IsModelTab)
            return;
        (modelName, modelSource) = (Path.GetFileName(path), path);
        RaiseFileShown();
    }

    // Closed with the tab.
    private void ReleaseModel()
    {
        modelTextures?.CloseDocument();
        modelTextures?.Shutdown();
    }

    // The list keeps its rows, and its place, while the folder's files are the same.
    private void RefreshFolderFiles()
    {
        if (!IsFileTab)
            return;
        List<EntryItem> found = [.. entries.Where(item => IsOfKind(item, listsModels))];
        if (!found.Select(item => item.Name).SequenceEqual(folderFiles.Select(item => item.Name)))
            folderFiles.ResetItems(found);
        OnPropertyChanged(nameof(FolderHasBothKinds));
    }

    private void OnFileTabTextures(string? property)
    {
        if (!IsFileTab || IsModelTab)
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
