using System.Diagnostics;
using Avalonia.Input;
using Avalonia.Threading;
using HikariHopper.Core;
using HikariHopper.Core.Search;
using HikariHopper.Games.Gta5.Files;
using HikariHopper.Infrastructure;
using HikariHopper.Textures;

namespace HikariHopper.ViewModels;

// Entry selection (click, Ctrl/Shift, select-all, marquee), clipboard copies and drag-out staging.
public sealed partial class ExplorerViewModel
{
    private HashSet<int> selectedRows = [];
    private int selectedIndex = -1;
    private int selectionAnchor = -1;
    private string selectedName = "";
    private string selectedSize = "";
    private string selectedPath = "";
    private HashSet<int> marqueeBaseSelection = [];
    private KeyModifiers marqueeModifiers;
    private DragStaging? dragStaging;
    // What a drag out of an archive carries, written only once it's dropped (FinishEntryDrag).
    private List<EntryRecord>? dragPending;
    // What a drag of search results carries: the results, and where each is staged to be written as it's dropped.
    private (List<SearchHit> Hits, List<string> Paths)? dragPendingHits;

    /// <summary>"name" for one entry, "N items" for several, empty without a selection.</summary>
    public string SelectedName => selectedName;

    /// <summary>Formatted total size of the selection, empty without a selection.</summary>
    public string SelectedSize => selectedSize;

    /// <summary>The current (keyboard focus) row, or -1.</summary>
    public int SelectedIndex => selectedIndex;

    public bool HasSelection => selectedRows.Count > 0;

    public int SelectionCount => selectedRows.Count;

    /// <summary>Whether what's selected is in archives, where nothing deleted can be had back; null for some in and some out of them.</summary>
    internal bool? SelectionInArchives
    {
        get
        {
            if (!SearchShowsLocation)
                return Provider.InArchive;
            bool[] found = [.. SelectedHits().Select(hit => PlaceOf(hit).InArchive).Distinct()];
            return found is [var all] ? all : null;
        }
    }

    public bool SelectionDeletable => SelectedEntries().Count > 0 && Provider.ArchiveWritable;

    /// <summary>Selects one row; Ctrl toggles it, Shift extends from the anchor (both: adds the range).</summary>
    public void SelectEntry(int row, KeyModifiers modifiers = KeyModifiers.None)
    {
        if (EntryAt(row) is null)
        {
            ClearSelection();
            return;
        }

        bool control = modifiers.HasFlag(KeyModifiers.Control);
        bool shift = modifiers.HasFlag(KeyModifiers.Shift);
        if (shift)
        {
            int anchor = selectionAnchor >= 0 ? selectionAnchor : row;
            var interval = Interval(anchor, row);
            if (control)
                interval.UnionWith(selectedRows);
            SetSelection(interval, row, anchor);
            return;
        }
        if (control)
        {
            var selected = new HashSet<int>(selectedRows);
            if (!selected.Remove(row))
                selected.Add(row);
            SetSelection(selected, selected.Count > 0 ? row : -1, row);
            return;
        }
        SetSelection([row], row, row);
    }

    public void SelectAllEntries()
    {
        if (entries.Count == 0)
            return;
        SetSelection(Enumerable.Range(0, entries.Count).ToHashSet(), Math.Max(selectedIndex, 0), 0);
    }

    public void ClearEntrySelection() => ClearSelection();

    /// <summary>Starts a rubber-band selection; Ctrl toggles and Shift adds to the current selection.</summary>
    public void BeginMarqueeSelection(KeyModifiers modifiers)
    {
        marqueeBaseSelection = new HashSet<int>(selectedRows);
        marqueeModifiers = modifiers;
    }

    /// <summary>List view: the marquee covers the contiguous rows <paramref name="first"/>…<paramref name="last"/>.</summary>
    public void UpdateMarqueeSelection(int first, int last)
    {
        HashSet<int> interval = first >= 0 && last >= 0 ? Interval(first, last) : [];
        ApplyMarqueeSelection(interval, last, first);
    }

    /// <summary>Grid view: the marquee covers exactly <paramref name="rows"/>.</summary>
    public void UpdateMarqueeRows(IEnumerable<int> rows)
    {
        var selected = rows.Where(row => row >= 0 && row < entries.Count).ToHashSet();
        ApplyMarqueeSelection(selected, selected.Count > 0 ? selected.Max() : -1, selected.Count > 0 ? selected.Min() : -1);
    }

    public void EndMarqueeSelection()
    {
        marqueeBaseSelection.Clear();
        marqueeModifiers = KeyModifiers.None;
    }

    private void ApplyMarqueeSelection(HashSet<int> interval, int currentHint, int anchorHint)
    {
        HashSet<int> selected;
        if (marqueeModifiers.HasFlag(KeyModifiers.Control))
        {
            selected = new HashSet<int>(marqueeBaseSelection);
            selected.SymmetricExceptWith(interval);
        }
        else if (marqueeModifiers.HasFlag(KeyModifiers.Shift))
        {
            selected = new HashSet<int>(marqueeBaseSelection);
            selected.UnionWith(interval);
        }
        else
        {
            selected = new HashSet<int>(interval);
        }
        int current = selected.Contains(currentHint) ? currentHint : selected.Count > 0 ? selected.Max() : -1;
        int anchor = interval.Contains(anchorHint) ? anchorHint : interval.Count > 0 ? interval.Min() : -1;
        SetSelection(selected, current, anchor);
    }

    private static HashSet<int> Interval(int first, int last) =>
        Enumerable.Range(Math.Min(first, last), Math.Abs(last - first) + 1).ToHashSet();

    private void SetSelection(HashSet<int> rows, int current, int anchor, bool force = false)
    {
        var selected = rows.Where(row => EntryAt(row) is not null).ToHashSet();
        int resolvedCurrent = EntryAt(current) is not null ? current : -1;
        if (!force && selected.SetEquals(selectedRows) && resolvedCurrent == selectedIndex && anchor == selectionAnchor)
            return;
        selectedRows = selected;
        SetModelSelectedRows(selected);
        selectedIndex = resolvedCurrent;
        selectionAnchor = anchor;
        List<EntryRecord> selection = SelectedEntries();
        if (selection.Count == 1)
        {
            selectedName = selection[0].Name;
            selectedPath = selection[0].Path;
        }
        else if (selection.Count > 0)
        {
            selectedName = $"{selection.Count} items";
            selectedPath = "";
        }
        else
        {
            selectedName = "";
            selectedPath = "";
        }
        selectedSize = selection.Count > 0 ? Formatting.FormatSize(selection.Sum(entry => entry.Size)) : "";
        RaiseAll(SelectionProperties);
    }

    /// <summary>Updates <see cref="EntryItem.Selected"/> only for rows whose state changed.</summary>
    private void SetModelSelectedRows(HashSet<int> rows)
    {
        var selected = rows.Where(row => row >= 0 && row < entries.Count).ToHashSet();
        foreach (int row in modelSelectedRows.Except(selected))
            entries[row].Selected = false;
        foreach (int row in selected.Except(modelSelectedRows))
            entries[row].Selected = true;
        modelSelectedRows.Clear();
        modelSelectedRows.UnionWith(selected);
    }

    private List<EntryRecord> SelectedEntries() =>
        selectedRows.Order().Select(EntryAt).OfType<EntryRecord>().ToList();

    private void ClearSelection()
    {
        marqueeBaseSelection.Clear();
        marqueeModifiers = KeyModifiers.None;
        selectedRows.Clear();
        SetModelSelectedRows([]);
        selectedIndex = -1;
        selectionAnchor = -1;
        selectedName = "";
        selectedSize = "";
        selectedPath = "";
        RaiseAll(SelectionProperties);
    }

    private void SelectEntriesByName(IEnumerable<string> names)
    {
        var keys = names.Select(CaseFold).ToHashSet(StringComparer.Ordinal);
        var rows = Enumerable.Range(0, entries.Count).Where(row => keys.Contains(CaseFold(entries[row].Name))).ToHashSet();
        if (rows.Count > 0)
        {
            int current = rows.Min();
            SetSelection(rows, current, current, force: true);
        }
    }

    /// <summary>Copies the selected names, one per line.</summary>
    public void CopySelectedName()
    {
        List<EntryRecord> selection = SelectedEntries();
        if (selection.Count == 0)
            return;
        _ = AppServices.Clipboard.SetTextAsync(string.Join("\n", selection.Select(entry => entry.Name)));
        SetStatus($"Copied {(selection.Count == 1 ? "name" : $"{selection.Count} names")}");
    }

    /// <summary>Copies full paths: <c>C:\…\file</c> for loose items, <c>archive.rpf::inner/path</c> inside RPFs.</summary>
    /// <summary>
    /// Where Windows Explorer goes for <see cref="ShowInExplorer"/>: the one item selected, shown selected in its folder;
    /// with nothing selected, the folder shown, opened. Only what is on disk itself: Explorer can't look inside an RPF,
    /// so there is nowhere to go for anything in one, nor for the folders shown inside it. None for several items either.
    /// </summary>
    internal (string Path, bool Select)? ExplorerTarget()
    {
        if (!HasWorkspace)
            return null;
        List<EntryRecord> selection = SelectedEntries();
        if (selection.Count > 1)
            return null;
        if (selection.Count == 1 && SearchShowsLocation)
        {
            if (SelectedHits() is not [SearchHit hit])
                return null;
            HitPlace place = PlaceOf(hit);
            return place.InArchive ? null : (place.LooseFull, true);
        }
        if (Provider.InArchive)
            return null;
        if (Provider.LoosePath.Length == 0)
            return null;
        return selection.Count == 1
            ? (Path.GetFullPath(GameChildPath(selection[0].Path)), true)
            : (Path.TrimEndingDirectorySeparator(Path.GetFullPath(GameChildPath(CurrentPath))), false);
    }

    /// <summary>Whether <see cref="ShowInExplorer"/> has somewhere to go.</summary>
    public bool CanShowInExplorer => ExplorerTarget() is not null;

    /// <summary>Opens Windows Explorer at a path, with it selected in its folder or opened; tests replace it.</summary>
    internal static Action<string, bool> RevealInExplorer { get; set; } = (path, select) =>
    {
        var start = new ProcessStartInfo("explorer.exe", select ? $"/select,\"{path}\"" : $"\"{path}\"") { UseShellExecute = false };
        Process.Start(start)?.Dispose();
    };

    /// <summary>
    /// Shows the selected item in Windows Explorer, or opens the folder shown when nothing is selected (see
    /// <see cref="ExplorerTarget"/>).
    /// </summary>
    public void ShowInExplorer()
    {
        if (ExplorerTarget() is not { } target)
            return;
        if (!(target.Select ? File.Exists(target.Path) || Directory.Exists(target.Path) : Directory.Exists(target.Path)))
        {
            SetStatus($"Not found on disk: {Path.GetFileName(target.Path)}");
            return;
        }
        try
        {
            RevealInExplorer(target.Path, target.Select);
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            SetStatus($"Could not open Explorer: {error.Message}");
        }
    }

    private string CopyPathOf(EntryRecord entry) =>
        Provider.InArchive ? $"{Provider.ArchivePath}::{entry.Path}" : GameChildPath(entry.Path);

    public void CopySelectedPath()
    {
        List<EntryRecord> selection = SelectedEntries();
        if (selection.Count == 0)
            return;
        if (SearchShowsLocation)
        {
            CopySearchPaths(SelectedHits());
            return;
        }
        List<string> values = [.. selection.Select(CopyPathOf)];
        _ = AppServices.Clipboard.SetTextAsync(string.Join("\n", values));
        SetStatus($"Copied {(values.Count == 1 ? "path" : $"{values.Count} paths")}");
    }

    /// <summary>
    /// Prepares a native drag of the selection (selecting <paramref name="row"/> first when it is not selected)
    /// and returns the local files to drag as copies, together with <see cref="EntryDragMime"/>. Archived
    /// entries are staged in a folder that lives until the next drag or until the tab closes: empty until the drop,
    /// which writes them with <see cref="FinishEntryDrag"/>, so a drag of many starts at once. Returns an empty list when
    /// nothing can be dragged.
    /// </summary>
    public IReadOnlyList<string> StartEntryDrag(int row)
    {
        if (EntryOperationBusy)
            return [];
        // Results live all over the game: staged in one folder, as the shell drags files that share one.
        if (SearchShowsLocation)
            return StartSearchDrag(row);
        if (!selectedRows.Contains(row))
            SelectEntry(row);
        List<EntryRecord> selection = SelectedEntries();
        if (selection.Count == 0)
            return [];
        List<string> paths;
        try
        {
            ReleaseDragStaging();
            if (Provider.InArchive)
            {
                dragStaging = new DragStaging();
                paths = Provider.StageEntries(selection, dragStaging.Name);
                dragPending = selection;
            }
            else
            {
                paths = Provider.ExportEntries(selection, "");
            }
        }
        catch (Exception error) when (OperationErrors.IsExpected(error))
        {
            SetStatus($"Could not extract selection: {error.Message}");
            return [];
        }
        SetStatus(paths.Count == 1 ? "Dragging one item as a copy" : $"Dragging {paths.Count} items as copies");
        return paths;
    }

    /// <summary>Whether the files of the drag started last are still to be written: it carries archived entries.</summary>
    public bool EntryDragPending => dragPending is not null || dragPendingHits is not null;

    /// <summary>
    /// Writes the files of the drag started last, as it's dropped: out of the archive into where it staged them, as an
    /// operation of the tab, with its progress and Cancel. True once they are written, false when they couldn't be or
    /// it was cancelled, so the drop doesn't happen; true at once with nothing to write.
    /// </summary>
    public Task<bool> FinishEntryDrag()
    {
        if (dragPendingHits is { } hits)
            return FinishSearchDrag(hits);
        if (dragPending is not { } entries || dragStaging is not { } staging)
            return Task.FromResult(true);
        dragPending = null;
        string noun = entries.Count == 1 ? entries[0].Name : $"{entries.Count} items";
        var written = new TaskCompletionSource<bool>();
        bool started = StartReadOperation($"Copying {noun}…", () => Provider.ExportEntries(entries, staging.Name), _ =>
        {
            SetStatus($"Dropped {noun}");
            written.TrySetResult(true);
        }, "copy", failed: () => written.TrySetResult(false),
            cancelled: stopped => CancelledStatus($"Copying {noun}…", "nothing was dropped"));
        return started ? written.Task : Task.FromResult(false);
    }

    private void ReleaseDragStaging()
    {
        // One never dropped holds nothing anybody reads.
        if (EntryDragPending)
            dragStaging?.Cleanup();
        else
            dragStaging?.Retire();
        dragStaging = null;
        dragPending = null;
        dragPendingHits = null;
    }

    /// <summary>Whether the one selected item is something <see cref="ActivateEntry"/> opens.</summary>
    public bool CanOpenSelection => SelectedEntries() is [var entry] && Opens(entry);

    /// <summary>
    /// What <see cref="ActivateEntry"/> opens: folders, RPFs, YTD texture dictionaries, text files, images, animations, and
    /// the 3D viewer's collisions, navmeshes and drawables.
    /// </summary>
    internal static bool Opens(EntryRecord entry) =>
        entry.IsDirectory
        || ArchiveFormat.IsArchive(entry.Name)
        || Textures.TextureDictionaryFormat.IsDictionary(entry.Name)
        || TextDocument.IsTextName(entry.Name)
        || ImageViewerViewModel.CanOpen(entry.Name)
        || IsModelName(entry.Name)
        || IsAnimationName(entry.Name);

    /// <summary>Enter/double-click: opens folders, RPFs, YTD texture dictionaries, text files, images and 3D files.</summary>
    public void ActivateEntry(int row)
    {
        if (EntryOperationBusy)
            return;
        if (SearchShowsLocation)
        {
            if (EntryAt(row)?.NativeEntry is SearchHit hit)
            {
                SelectEntry(row);
                OpenHit(hit, open: true);
            }
            return;
        }
        // From the folder's own search, a folder opened is where the search ends.
        if (searching && EntryAt(row) is { IsDirectory: true })
            EndSearch();
        if (EntryAt(row) is not { } entry)
            return;
        SelectEntry(row);
        if (entry.IsDirectory)
        {
            Navigate(Provider.InArchive ? RpfProvider.EntryLocalPath(entry) : entry.Path);
            return;
        }
        if (KindOf(entry.Name) is { } kind)
        {
            // In a tab of its own; over this one with nobody to make it.
            if (RequestFileTab(PathOf(entry.Name)))
                return;
            if (kind == TabFileKind.Textures)
                OpenTextureDictionary(entry);
            else if (kind == TabFileKind.Text)
                OpenTextFile(entry);
            else if (kind == TabFileKind.Animation)
                OpenAnimationFile(entry);
            else
                OpenModelFile(entry);
            return;
        }
        if (ImageViewerViewModel.CanOpen(entry.Name))
        {
            OpenImageFile(entry);
            return;
        }
        if (!ArchiveFormat.IsArchive(entry.Name))
            return;
        OpenArchiveEntry(entry);
    }

    private RecentFile RecentSource(string source)
    {
        string folder = gameHits ? "" : FolderPath;
        string path = source.Replace("::", "\\").Replace('/', '\\');
        return new RecentFile(GamePath, folder, GameEditionId, Path.Combine(folder.Length > 0 ? folder : GamePath, path));
    }

    /// <summary>Reads a text file and hands it to the text viewer, unless it is too big or isn't really text.</summary>
    private bool OpenTextFile(EntryRecord entry)
    {
        if (entry.Size > TextDocument.MaxSize)
        {
            SetStatus($"{entry.Name} is too large to view ({Formatting.FormatSize(entry.Size)})");
            return false;
        }
        byte[] data;
        string source;
        try
        {
            data = Provider.ReadEntryBytes(entry);
            source = Provider.EntrySourcePath(entry);
        }
        catch (Exception error) when (OperationErrors.IsExpected(error))
        {
            SetStatus($"Could not open {entry.Name}: {error.Message}");
            return false;
        }
        if (!TextDocument.LooksLikeText(data))
        {
            SetStatus($"{entry.Name} isn't a text file");
            return false;
        }
        RecentSource(CopyPathOf(entry)).Remember();
        TabFileKind before = IsFileTab ? TakeTab(TabFileKind.Text, entry.Name, source) : default;
        TextFileOpened?.Invoke(this, new TextFile(TextDocument.Load(entry.Name, data)) { SaveTarget = SaveTargetOf(entry) });
        if (IsFileTab)
            FileShown(before);
        // On its own tab the name is said already.
        SetStatus(IsFileTab ? "" : $"Opened {entry.Name}");
        return true;
    }

    /// <summary>Reads an image file and hands it to the image viewer, which decodes it; unless it is too big.</summary>
    private void OpenImageFile(EntryRecord entry)
    {
        if (entry.Size > ImageViewerViewModel.MaxSize)
        {
            SetStatus($"{entry.Name} is too large to view ({Formatting.FormatSize(entry.Size)})");
            return;
        }
        byte[] data;
        try
        {
            data = Provider.ReadEntryBytes(entry);
        }
        catch (Exception error) when (OperationErrors.IsExpected(error))
        {
            SetStatus($"Could not open {entry.Name}: {error.Message}");
            return;
        }
        RecentSource(CopyPathOf(entry)).Remember();
        ImageFileOpened?.Invoke(this, new ImageViewerViewModel(entry.Name, data));
        SetStatus($"Opened {entry.Name}");
    }

    /// <summary>The largest 3D file the explorer opens, and its embedded textures read again; lowered by tests.</summary>
    internal long ModelSizeLimit { get; set; } = ModelFile.MaxSize;

    /// <summary>Reads a collision, navmesh or drawable file and hands it to the 3D viewer; unless it is too big.</summary>
    private bool OpenModelFile(EntryRecord entry)
    {
        if (entry.Size > ModelSizeLimit)
        {
            SetStatus($"{entry.Name} is too large to view ({Formatting.FormatSize(entry.Size)})");
            return false;
        }
        byte[] data;
        string source;
        try
        {
            data = Provider.ReadEntryBytes(entry);
            source = Provider.EntrySourcePath(entry);
        }
        catch (Exception error) when (OperationErrors.IsExpected(error))
        {
            SetStatus($"Could not open {entry.Name}: {error.Message}");
            return false;
        }
        RecentSource(CopyPathOf(entry)).Remember();
        TabFileKind before = IsFileTab ? TakeTab(TabFileKind.Model, entry.Name, source) : default;
        ModelFileOpened?.Invoke(this, ModelFileOf(entry, data) with { SaveTarget = SaveTargetOf(entry) });
        if (IsFileTab)
            FileShown(before);
        // On its own tab the name is said already.
        SetStatus(IsFileTab ? "" : $"Opened {entry.Name}");
        return true;
    }

    private ModelFile ModelFileOf(EntryRecord entry, byte[] data)
    {
        var (dictionaries, paths) = DictionariesBeside(entry);
        return WithGameInputs(new ModelFile(entry.Name, data)
        {
            Source = new(Provider.Game, entry.ArchiveItem?.Node.Root.SourcePath),
            Dictionaries = dictionaries,
            DictionaryPaths = paths,
            Nearby = NearbyDictionaries(entry),
        }, Provider.Game, GamePathOf(entry));
    }

    /// <summary>
    /// Reads a dictionary of animation clips and hands it to its page, with the objects it animates: those whose models
    /// are beside it, and the game's own. Only on a tab of its own.
    /// </summary>
    private bool OpenAnimationFile(EntryRecord entry)
    {
        byte[] data;
        string source;
        try
        {
            data = Provider.ReadEntryBytes(entry);
            source = Provider.EntrySourcePath(entry);
        }
        catch (Exception error) when (OperationErrors.IsExpected(error))
        {
            SetStatus($"Could not open {entry.Name}: {error.Message}");
            return false;
        }
        LoadedGame? game = Provider.Game;
        // Outside a game, the one whose resources start as it does.
        GameModule? module = game?.Module?.IsAnimation(entry.Name) == true ? game.Module : GameCatalog.Modules.FirstOrDefault(each =>
            each.IsAnimation(entry.Name) && each.Models is { } models && data.Length >= 4 && models.Magic == BitConverter.ToUInt32(data));
        if (module is null || !IsFileTab)
        {
            SetStatus($"{entry.Name} isn't a file HikariHopper reads");
            return false;
        }
        RecentSource(CopyPathOf(entry)).Remember();
        // One a name: of a drawable and a fragment of the same, the game has the fragment.
        Dictionary<string, EntryRecord> beside = FolderRecords().Where(record => !record.IsDirectory && ModelFile.IsDrawableName(record.Name))
            .OrderByDescending(record => record.Name.EndsWith(".yft", StringComparison.OrdinalIgnoreCase))
            .DistinctBy(record => record.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(record => record.Name, StringComparer.OrdinalIgnoreCase);
        TabFileKind before = TakeTab(TabFileKind.Animation, entry.Name, source);
        AnimationFileOpened?.Invoke(this, new AnimationFile(entry.Name, module.ReadAnimations(module == game?.Module ? game : null, data, [.. beside.Keys]), Open));
        FileShown(before);
        SetStatus("");
        return true;

        ModelFile Open(Rendering.Animation.AnimatedObject item)
        {
            ModelFile model = item is { GamePath: { } path, Read: { } read }
                ? WithGameInputs(new ModelFile(item.File, read()) { Source = new(game, null) }, game, path)
                // The archive's reader is the explorer's, on the UI thread.
                : Dispatcher.UIThread.CheckAccess() ? Beside() : Dispatcher.UIThread.Invoke(Beside);
            return model with { GameAnimation = Task.FromResult<Rendering.Animation.SceneAnimation?>(item.Animation) };

            ModelFile Beside() => ModelFileOf(beside[item.File], Provider.ReadEntryBytes(beside[item.File]));
        }
    }

    /// <summary>Opens the model of an object a dictionary of clips animates, in a tab of its own: this one stays.</summary>
    internal void OpenAnimated(Rendering.Animation.AnimatedObject item)
    {
        IsTemporary = false;
        if (item.GamePath is { } path)
            RequestFileTab(Path.Combine(GamePath, path.Replace('/', '\\')), folder: "");
        else
            OpenFolderFile(item.File);
    }

    /// <summary>
    /// <paramref name="model"/> with what its game gives the 3D viewer for it (<see cref="GameModule.ModelInputs"/>):
    /// the dictionaries its textures are in, its collision materials, its sky; as it is outside a game.
    /// </summary>
    private static ModelFile WithGameInputs(ModelFile model, LoadedGame? game, string? gamePath)
    {
        if (game?.Module?.ModelInputs(game, model.Name, gamePath) is not { } inputs)
            return model;
        return model with
        {
            GameDictionaries = inputs.Dictionaries,
            GameHolding = inputs.Holding,
            CollisionMaterials = inputs.CollisionMaterials,
            GameSky = inputs.Sky,
            GamePaints = (inputs as GtaModelGameInputs)?.Paints,
            GameAnimation = inputs.Animation,
        };
    }

    /// <summary>An entry's path from the game folder, RPFs as folders; null outside a game or an RPF from outside it.</summary>
    private string? GamePathOf(EntryRecord entry)
    {
        // A folder open with the game isn't in the game's folder.
        if (Provider.Game is null || Provider.HasFolder)
            return null;
        string local = currentPath == "." ? entry.Name : $"{currentPath}/{entry.Name}";
        if (!Provider.InArchive)
            return local;
        return Provider.ArchiveGamePath.Length == 0 ? null
            : string.Join('/', new[] { Provider.ArchiveGamePath, Provider.ArchivePrefix, local }.Where(part => part.Length > 0));
    }


    /// <summary>
    /// The texture dictionaries in the same folder that usually hold a drawable's textures when it doesn't embed them
    /// (<see cref="ModelFile.DictionaryNames"/>), in that order; none for other files, and those that can't be read
    /// are left out.
    /// </summary>
    private (IReadOnlyList<byte[]> Data, IReadOnlyList<string> Paths) DictionariesBeside(EntryRecord entry)
    {
        var found = new List<byte[]>();
        var paths = new List<string>();
        List<EntryRecord> folder = FolderRecords();
        foreach (string wanted in ModelFile.DictionaryNames(entry.Name))
        {
            if (folder.FirstOrDefault(sibling => string.Equals(sibling.Name, wanted, StringComparison.OrdinalIgnoreCase))
                is not { } sibling || sibling.Size > ModelFile.MaxSize)
                continue;
            try
            {
                found.Add(Provider.ReadEntryBytes(sibling));
                paths.Add(PathOf(sibling.Name));
            }
            catch (Exception error) when (OperationErrors.IsExpected(error))
            {
            }
        }
        return (found, paths);
    }

    /// <summary>
    /// The folder's other texture dictionaries, for a drawable's textures that neither it nor the dictionaries named
    /// for it hold, in name order; each is read only when the search reaches it, while the viewer reads the file in
    /// the background. The archive reader is the explorer's, so the read itself happens on the UI thread.
    /// </summary>
    // Not kept parsed (they have no key): they are read through the explorer's own copy of the archive, which can be
    // older than the file on disk; the game's lists of a model's dictionaries, read afresh, hold the ones models share.
    private IReadOnlyList<Rendering.NearbyDictionary> NearbyDictionaries(EntryRecord entry)
    {
        if (!ModelFile.IsDrawableName(entry.Name))
            return [];
        var named = ModelFile.DictionaryNames(entry.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        RpfProvider provider = Provider;
        return [.. FolderRecords()
            .Where(sibling => !sibling.IsDirectory && Textures.TextureDictionaryFormat.IsDictionary(sibling.Name) && !named.Contains(sibling.Name))
            .Select(sibling => (sibling, Path: PathOf(sibling.Name)))
            .Select(each => new Rendering.NearbyDictionary(each.sibling.Name, each.sibling.Size,
                () => Dispatcher.UIThread.CheckAccess() ? provider.ReadEntryBytes(each.sibling) : Dispatcher.UIThread.Invoke(() => provider.ReadEntryBytes(each.sibling))) { Where = () => each.Path })];
    }

    /// <summary>
    /// Everything in the open folder, whatever the folder filter shows, in name order: a model's texture dictionaries
    /// are found there even when the filter hides them, and searched in an order the sort doesn't change.
    /// </summary>
    private List<EntryRecord> FolderRecords()
    {
        try
        {
            return [.. Provider.Entries(currentPath).OrderBy(record => record.Name, StringComparer.OrdinalIgnoreCase)];
        }
        catch (Exception error) when (OperationErrors.IsExpected(error))
        {
            return [];
        }
    }

    private void OpenArchiveEntry(EntryRecord entry)
    {
        bool isNested = entry.ArchiveItem is not null;
        string focusPath = isNested ? NestedArchiveKey(entry.Path) : "";
        string statusText;
        try
        {
            if (isNested)
            {
                Provider.OpenNested(entry);
                statusText = "Opened nested archive";
            }
            else
            {
                Provider.OpenArchive(entry.NativeEntry is FileSystemInfo info ? info.FullName : GameChildPath(entry.Path));
                statusText = $"Opened {entry.Name}";
            }
        }
        catch (Exception error) when (OperationErrors.IsExpected(error))
        {
            SetStatus($"Could not open archive: {error.Message}");
            return;
        }
        if (isNested)
            expandedNodes.Add(focusPath);
        else
            ClearArchiveExpansion();
        ResetNavigation();
        ExpandCurrentBranch();
        UpdateTreeFocus(focusPath, -1);
        PublishWorkspace();
        SetStatus(statusText);
    }
}

/// <summary>A temporary folder for dragged archive entries, like Python's <c>TemporaryDirectory</c>.</summary>
internal sealed class DragStaging
{
    public DragStaging()
    {
        Name = Directory.CreateTempSubdirectory("HikariHopper-").FullName;
        AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
    }

    public string Name { get; }

    /// <summary>How long a folder another drag or copy took the place of is kept (<see cref="Retire"/>).</summary>
    internal static TimeSpan KeptFor { get; set; } = TimeSpan.FromMinutes(30);

    /// <summary>
    /// Another drag or copy takes its place: it goes in a while, or as the app closes, as Explorer may still be copying
    /// what was dropped or pasted out of it.
    /// </summary>
    public void Retire() => Task.Delay(KeptFor).ContinueWith(_ => Cleanup(), TaskScheduler.Default);

    /// <summary>Deletes the folder, ignoring errors (a drop target may still hold a file open).</summary>
    public void Cleanup()
    {
        AppDomain.CurrentDomain.ProcessExit -= OnProcessExit;
        try
        {
            Directory.Delete(Name, recursive: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }
    }

    private void OnProcessExit(object? sender, EventArgs e) => Cleanup();
}
