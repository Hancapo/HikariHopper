using System.Diagnostics;
using Avalonia;
using Avalonia.Threading;
using HikariHopper.Core;
using HikariHopper.Infrastructure;
using HikariHopper.Rendering.World;
using HikariHopper.ViewModels;

namespace HikariHopper.Views;

// The mod's folder open beside the world: its maps in the world, and its other files in tabs of their own.
internal sealed partial class WorldView
{
    // How long opening maps holds a frame up, in milliseconds: the world goes on moving while a mod's come in.
    private const int OpeningSlice = 12;

    // The longest a frame is waited for between them, in milliseconds.
    private const int FrameWait = 50;

    private Project? watched;
    private bool openingMaps;

    // What's to be said once the project's maps are in: each that comes in clears what's said.
    private string? unsaid;

    private void SetUpProject()
    {
        MapsPanel.ProjectRequested += path => _ = OpenProject(path);
        MapsPanel.PickProjectRequested += folder => _ = PickProject(folder);
        MapsPanel.CloseProjectRequested += () => _ = CloseProject();
        MapsPanel.NewProjectRequested += () => _ = NewProject();
        MapsPanel.CloseAllRequested += () => _ = CloseMaps();
        MapsPanel.FileRequested += OpenProjectFile;
        MapsPanel.FileMenuRequested += OpenFileMenu;
        MapsPanel.RootMenuRequested += OpenRootMenu;
        MapsPanel.AddFilesRequested += () => _ = AddProjectFiles();
        MapsPanel.SettingsRequested += () => _ = EditProject();
        MapsPanel.ConvertRequested += () => _ = ConvertProject();
        MapsPanel.RevealRequested += path => Reveal(path, select: false);
    }

    // The project of the maps shown, followed as its folder changes: read again, as it may have changed unseen.
    private void ShowProjectOf(MapEdits? now, bool open = true)
    {
        if (!ReferenceEquals(watched, now?.Project))
        {
            if (watched is not null)
                watched.Stale -= OnProjectStale;
            watched = now?.Project;
            if (watched is not null)
                watched.Stale += OnProjectStale;
        }
        if (open && watched is not null && streamed is not null)
            _ = ReadProject();
        else
            _ = UseAssets();
    }

    // The files the world last had of the project, and of which project and world.
    private (WorldIndex? Index, Project? Project, ProjectFile[] Files, string? Names) used = (null, null, [], null);
    private bool usingAssets;

    /// <summary>
    /// Has the world draw with the project's own models and textures, and know the objects it defines; read again where
    /// they changed, off this thread. What's drawn of the ones that did stays as it was until then.
    /// </summary>
    private async Task UseAssets()
    {
        if (usingAssets)
            return;
        usingAssets = true;
        try
        {
            // Again while it's another by the time it's read.
            while (streamed is { } index)
            {
                Project? project = maps?.Project;
                IReadOnlyList<ProjectFile> games = await ReadEdits(maps, project);
                if (!ReferenceEquals(streamed, index) || !ReferenceEquals(maps?.Project, project))
                    continue;
                ProjectFile[] files = [.. (project?.Files ?? []).Where(file => (file.Extension == "ycd" || file.Kind is ProjectFileKind.Archetypes or ProjectFileKind.Drawable or ProjectFileKind.DrawableDictionary or ProjectFileKind.Fragment or ProjectFileKind.Textures or ProjectFileKind.Collision)
                    && !project!.IsElsewhere(file.Path)).Select(file => edited.TryGetValue(file.Path, out var edit) ? file with { Edited = edit.Data, Stamp = edit.Stamp } : file), .. games];
                // What they're called can change without them.
                string names = string.Join('|', files.Select(NameOf));
                if (ReferenceEquals(used.Index, index) && ReferenceEquals(used.Project, project) && files.SequenceEqual(used.Files) && names == used.Names)
                    return;
                ProjectAssets? assets = null;
                if (files.Length > 0)
                {
                    (string, ProjectFile)[] named = [.. files.Select(file => (NameOf(file), file))];
                    assets = await Task.Run(() => index.ReadProject(named));
                    if (!ReferenceEquals(streamed, index) || !ReferenceEquals(maps?.Project, project))
                        continue;
                }
                used = (index, project, files, names);
                Use(index, project, assets);

                string NameOf(ProjectFile file) => games.Contains(file) ? file.Name.ToLowerInvariant() : project!.MapName(file);
            }
            // Without a world, none is held on to.
            used = (null, null, [], null);
            edited.Clear();
        }
        finally
        {
            usingAssets = false;
        }
    }

    // The project's files changed in their tabs and not saved, as they were last written for the world: by their paths,
    // each with the change it was at.
    private readonly Dictionary<string, (object Change, byte[] Data, (long, DateTime) Stamp)> edited = new(StringComparer.OrdinalIgnoreCase);
    private long editsRead;

    // Writes again those changed since, and gives the game's: they're in the world as the project's copies of them would
    // be, but for one it has already. One that can't be written is in the world as its file has it.
    private async Task<IReadOnlyList<ProjectFile>> ReadEdits(MapEdits? all, Project? project)
    {
        (FileEdit Edit, ProjectFile? Game)[] found = project is null ? [] : [.. (bridge?.EditsOpen?.Invoke() ?? [])
            .Select(edit => (edit, project.Has(edit.Source) ? null : all!.CopyFor(edit.Source) is { Problem: null } copy ? copy.Source : null))
            .Where(each => each.Item2 is not null || project.Has(each.edit.Source))];
        all?.SetFiles([.. found.Select(each => new UnsavedProjectFile(each.Game ?? project!.Files.FirstOrDefault(file => string.Equals(file.Path, each.Edit.Source, StringComparison.OrdinalIgnoreCase))
            ?? new ProjectFile(each.Edit.Source, ProjectFileKind.Other), each.Game is not null, each.Edit.Save, each.Edit.Show))]);
        FileEdit[] open = [.. found.Select(each => each.Edit)];
        foreach (string gone in edited.Keys.Except(open.Select(edit => edit.Source), StringComparer.OrdinalIgnoreCase).ToArray())
            edited.Remove(gone);
        foreach (FileEdit edit in open)
        {
            if (edited.TryGetValue(edit.Source, out var known) && known.Change.Equals(edit.Change))
                continue;
            edited.Remove(edit.Source);
            // Its stamp is no file's: each change is told from the one before, and from the file.
            if (await edit.Write() is { } data)
                edited[edit.Source] = (edit.Change, data, (data.Length, new DateTime(++editsRead)));
            else
                all!.Say($"Couldn’t show the changes to {ProjectFile.LeafOf(edit.Source)}: it can’t be written", failed: true);
        }
        return [.. found.Where(each => each.Game is not null && edited.ContainsKey(each.Edit.Source))
            .Select(each => each.Game! with { Edited = edited[each.Edit.Source].Data, Stamp = edited[each.Edit.Source].Stamp })];
    }

    private void Use(WorldIndex index, Project? project, ProjectAssets? assets)
    {
        ProjectAssets? before = index.Project;
        if (before is null && assets is null)
            return;
        Func<WorldAssetKey, bool> changed = index.UseProject(assets);
        streamer?.Forget(Viewport.Renderer, changed);
        foreach (WorldAssetKey asset in tints.Keys.Where(changed).ToArray())
            tints.Remove(asset);
        if (project is not null)
        {
            foreach (string file in before?.Problems.Keys ?? [])
                project.Problems.Remove(file);
            foreach (var (file, problem) in assets?.Problems ?? new Dictionary<string, string>())
            {
                project.Problems[file] = problem;
                unsaid = $"Couldn't read {Path.GetFileName(file)}: {problem}";
            }
        }
        Shelf.ShowProject(project is null || assets is not { Objects.Count: > 0 } ? null : new WorldObjectFolder(project.Name, [], assets.Objects), changed);
        if (maps is not { } all || all.Edition.Game.Module.MapFormat(all.Edition) is not { } format)
            return;
        // One following the pointer can be of an object that's gone.
        if (carried is not null && index.FindObject(carried.Item.Hash) != carried.Item)
            StopPlacing();
        Rendering.WorldPick[] picks = [.. Picks];
        if (all.Learn(index, format, before))
        {
            PutPlaced();
            Viewport.Renderer?.PickWorldPlacements(picks.Select(pick => all.Find(pick.Node) is { } own ? PickOf(own) : pick));
            ShowTools();
        }
        // Its interiors are others too.
        TellStreamer();
        if (project is not null)
            all.ProjectRead();
    }

    private void OnProjectStale() => Dispatcher.UIThread.Post(() => _ = ReadProject());

    /// <summary>Asks for a project's own file, or for any folder, which is a project from then on, and opens it.</summary>
    internal async Task PickProject(bool folder)
    {
        if (maps is not { } all)
            return;
        string? start = all.Project?.Folder ?? WorldToolSettings.Projects(all.Edition.Id).FirstOrDefault();
        string? picked = folder ? await AppServices.Dialogs.PickFolderAsync("Open a folder as a project", start)
            : (await AppServices.Dialogs.PickOpenFilesAsync("Open project", [new FileFilter("HikariHopper project", [$"*{ProjectSettings.Extension}"])], allowMultiple: false, startPath: start)).FirstOrDefault();
        if (picked is { Length: > 0 } && ReferenceEquals(maps, all))
            await OpenProject(picked);
    }

    // Makes a project's folder, with its own file in it, and opens it; one that's there already is opened.
    private async Task NewProject()
    {
        if (maps is not { } all)
            return;
        // Beside the last one.
        string? beside = Path.GetDirectoryName(all.Project?.Folder ?? WorldToolSettings.Projects(all.Edition.Id).FirstOrDefault());
        if (await NewProjectDialog.Ask(this, beside ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)) is { } folder && ReferenceEquals(maps, all))
            await MakeProject(folder);
    }

    /// <summary>Makes a project in a folder, made too if there isn't one, for the game and the DLC level shown, and opens it. Whether it did.</summary>
    internal async Task<bool> MakeProject(string folder)
    {
        if (maps is not { } all)
            return false;
        bool there = Directory.Exists(folder);
        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Serilog.Log.Error(error, "Couldn't make the project's folder");
            all.Say($"Couldn't make {Path.GetFileName(folder)}: {error.Message}", failed: true);
            return false;
        }
        if (await OpenProject(folder))
            return true;
        // Not opened, as something of the one before wasn't saved, say: nothing is left of it.
        if (there)
            return false;
        try
        {
            Directory.Delete(folder);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Serilog.Log.Warning(error, "Couldn't take the project's folder back");
        }
        return false;
    }

    /// <summary>
    /// Opens a mod's folder, or a project's own file, in the place of the one open, whose maps close first: with something
    /// not saved, as it's answered. A folder without a file of its own is given one. Whether it did; the status bar says
    /// what stopped it.
    /// </summary>
    internal async Task<bool> OpenProject(string path)
    {
        if (maps is not { } all || all.Edition.Game.Module.MapFormat(all.Edition) is not { } format)
            return false;
        Project opened;
        try
        {
            opened = await Project.Open(path, format);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException)
        {
            Serilog.Log.Error(error, "Couldn't open the project");
            all.Say($"Couldn't open {Path.GetFileName(Path.TrimEndingDirectorySeparator(path))}: {error.Message}", failed: true);
            return false;
        }
        // Opened by its folder again, it's the one open, whichever of its files that was by.
        if (string.Equals(all.Project?.Folder, opened.Folder, StringComparison.OrdinalIgnoreCase)
            && (!Project.IsOwnFile(path) || string.Equals(all.Project?.SettingsFile, opened.SettingsFile, StringComparison.OrdinalIgnoreCase)))
        {
            opened.Dispose();
            await ReadProject();
            return true;
        }
        // One for another game isn't opened in this one, whose objects and maps are others.
        if (!ProjectSettings.IsFor(opened.Settings.Game, all.Edition))
        {
            all.Say($"{opened.Name} is for {ProjectSettings.NameOf(opened.Settings.Game!)}: open it there", failed: true);
            opened.Dispose();
            return false;
        }
        if (!ReferenceEquals(maps, all) || all.Project is not null && !await LetGo(all, all.Maps, "the project closes") || !ReferenceEquals(maps, all))
        {
            opened.Dispose();
            return false;
        }
        string? unmade = null;
        if (!opened.HasSettings)
            try
            {
                await opened.Save(opened.SettingsIn(all.Edition, bridge?.WorldLevel?.Level));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // One that can't be written to can still be looked at.
                Serilog.Log.Error(error, "Couldn't make the project's own file");
                unmade = $"Couldn't make {Path.GetFileName(opened.SettingsFile)}: {error.Message}";
            }
        if (!ReferenceEquals(maps, all))
        {
            opened.Dispose();
            return false;
        }
        all.Together(() =>
        {
            // Maps open on their own stay when there was no project: they're saved into this one.
            if (all.Project is not null)
                CloseAll(all);
            all.Project = opened;
        });
        WorldToolSettings.AddProject(all.Edition.Id, opened.Folder);
        WorldToolSettings.Maps = true;
        unsaid = unmade;
        // At another level its maps come once that's shown.
        ShowProjectOf(all, open: !ShowLevelOf(opened));
        return true;
    }

    // Shows the world at the DLC level a project is for, when it's at another: whether it changes. One this installation
    // hasn't got is said, and the world stays as it is.
    private bool ShowLevelOf(Project project)
    {
        if (project.Settings.Level is not { } key || bridge is not { } model || model.WorldLevels.Count == 0 || model.WorldLevel is { } shown && IsAt(shown))
            return false;
        // By its pack in the other edition, where this one has none of that name.
        WorldLevel? level = model.WorldLevels.FirstOrDefault(IsAt) ?? model.WorldLevels.FirstOrDefault(each => each.IsOf(key));
        if (level is not null && level.Level == model.WorldLevel?.Level)
            return false;
        if (level is null)
        {
            unsaid = $"{project.Name} is made for a DLC level this game doesn't have: {key}";
            return false;
        }
        model.SetWorldLevel(level);
        return true;

        bool IsAt(WorldLevel level) => string.Equals(WorldLevel.Key(level.Level), key, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Has files from elsewhere in the project, picked by the user: its own file names them.</summary>
    internal async Task AddProjectFiles()
    {
        if (maps is not { Project: { } project } all)
            return;
        IReadOnlyList<string> files = await AppServices.Dialogs.PickOpenFilesAsync("Add files from elsewhere", [], allowMultiple: true);
        string[] added = [.. files.Where(file => !project.Has(file)).Select(project.Relative)];
        if (added.Length > 0)
            await SaveProject(all, project, project.SettingsIn(all.Edition, bridge?.WorldLevel?.Level) is var settings ? settings with { Outside = [.. settings.Outside, .. added] } : settings);
    }

    // Has a file from elsewhere in the project no more; the file stays where it is.
    private async Task TakeOut(string file)
    {
        if (maps is not { Project: { } project } all)
            return;
        EditedMap[] open = [.. all.Maps.Where(map => string.Equals(map.File, file, StringComparison.OrdinalIgnoreCase))];
        if (!await LetGo(all, open, "it leaves the project") || !ReferenceEquals(all.Project, project))
            return;
        string path = project.Relative(file);
        ProjectSettings settings = project.SettingsIn(all.Edition, bridge?.WorldLevel?.Level);
        if (await SaveProject(all, project, settings with { Outside = [.. settings.Outside.Where(own => !IsIt(own))] }))
            foreach (EditedMap map in open)
                all.Close(map);

        bool IsIt(string own) => string.Equals(own, path, StringComparison.OrdinalIgnoreCase)
            || string.Equals(Path.GetFullPath(own, project.Folder), file, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Shows the project's settings to change, and keeps them; for another game, it closes here.</summary>
    internal async Task EditProject()
    {
        if (maps is not { Project: { } project } all || bridge is not { } model)
            return;
        ProjectSettings was = project.Settings;
        if (await ProjectSettingsDialog.Edit(this, project, project.SettingsIn(all.Edition, model.WorldLevel?.Level), all.Edition, model.WorldLevels) is not { } settings
            || !ReferenceEquals(all.Project, project))
            return;
        // What isn't saved of the maps taken out, or of them all when it closes, is asked about first.
        bool closes = !ProjectSettings.IsFor(settings.Game, all.Edition);
        HashSet<string> kept = new(settings.Outside.Select(path => Path.GetFullPath(path, project.Folder)), StringComparer.OrdinalIgnoreCase);
        EditedMap[] leaving = [.. all.Maps.Where(map => closes || project.IsOutside(map.File) && !kept.Contains(map.File!))];
        if (!await LetGo(all, leaving, closes ? "the project closes" : "they leave the project") || !await SaveProject(all, project, settings))
            return;
        all.Together(() =>
        {
            foreach (EditedMap map in leaving)
                all.Close(map);
            if (closes)
                all.Project = null;
        });
        if (closes)
            ShowProjectOf(all);
        else if (settings.Level != was.Level)
            ShowLevelOf(project);
    }

    /// <summary>Makes the project for the other edition of its game in another folder, and opens it there; this one stays as it is.</summary>
    internal async Task ConvertProject()
    {
        if (maps is not { Project: { } project } all || all.Edition.Game.Module.MapFormat(all.Edition) is not { } format)
            return;
        GameEditionInfo from = project.EditionIn(all.Edition);
        if (format.ConvertsTo(from) is not { } to)
            return;
        // It's made from the files: what isn't saved is asked about first.
        if (!await LetGo(all, all.Maps, "the project is converted", all.Files) || !ReferenceEquals(all.Project, project))
            return;
        await project.Refresh();
        if (await ConvertProjectDialog.Ask(this, project, project.SettingsIn(all.Edition, bridge?.WorldLevel?.Level), from, to, format) is { } folder && ReferenceEquals(maps, all))
            await OpenProject(folder);
    }

    private async Task<bool> SaveProject(MapEdits all, Project project, ProjectSettings settings)
    {
        try
        {
            await project.Save(settings);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Serilog.Log.Error(error, "Couldn't save the project's own file");
            all.Say($"Couldn't save {Path.GetFileName(project.SettingsFile)}: {error.Message}", failed: true);
            return false;
        }
        if (ReferenceEquals(all.Project, project))
        {
            all.ProjectRead();
            _ = UseFiles();
        }
        return true;
    }

    /// <summary>Closes the project and every map open, once what isn't saved is let go.</summary>
    internal async Task CloseProject()
    {
        if (maps is not { Project: not null } all || !await LetGo(all, all.Maps, "the project closes"))
            return;
        all.Together(() =>
        {
            CloseAll(all);
            all.Project = null;
        });
        if (ReferenceEquals(maps, all))
            ShowProjectOf(all);
    }

    private static void CloseAll(MapEdits all)
    {
        foreach (EditedMap map in all.Maps.ToArray())
            all.Close(map);
    }

    // The folder read again: a map whose file is gone goes with it, unless there's something of it to save.
    private async Task ReadProject()
    {
        if (maps is not { Project: { } project } all)
            return;
        bool changed = await project.Refresh();
        if (!ReferenceEquals(all.Project, project))
            return;
        if (changed)
            all.Together(() =>
            {
                foreach (EditedMap map in all.Maps.Where(map => !map.Changed && project.Has(map.File) && !File.Exists(map.File)).ToArray())
                    all.Close(map);
                all.ProjectRead();
            });
        await UseFiles();
    }

    // Its objects first, which its maps know as they open.
    private async Task UseFiles()
    {
        await UseAssets();
        await OpenProjectMaps();
    }

    // Opens the project's maps that aren't, a few a frame: of the one open by then, if another takes its place meanwhile.
    // One that can't be is left in the list, saying why.
    private async Task OpenProjectMaps()
    {
        if (openingMaps)
            return;
        openingMaps = true;
        Project? of = null;
        int failed = 0;
        string said = "";
        try
        {
            while (maps is { Project: { } project } all && streamed is { } index)
            {
                if (!ReferenceEquals(of, project))
                    (of, failed) = (project, 0);
                HashSet<string> open = new(all.Maps.Select(map => map.File).OfType<string>(), StringComparer.OrdinalIgnoreCase);
                ProjectFile[] left = [.. project.Files.Where(file => file.Kind == ProjectFileKind.Map && !project.Problems.ContainsKey(file.Path) && !open.Contains(file.Path))];
                if (left.Length == 0)
                    break;
                EditedMap? current = all.Current;
                long start = Stopwatch.GetTimestamp();
                all.Together(() =>
                {
                    foreach (ProjectFile file in left)
                    {
                        string name = project.MapName(file);
                        string problem = "another map open has its name";
                        if (all.Maps.All(map => map.Name != name) && ReadMap(name, index.FindMap(name), file.Path, out problem) is { } map)
                        {
                            MapsPanel.Fold(map, fill: false);
                            current ??= map;
                        }
                        else
                        {
                            project.Problems[file.Path] = problem;
                            said = $"Couldn't open {file.Name}: {problem}";
                            failed++;
                        }
                        if (Stopwatch.GetElapsedTime(start).TotalMilliseconds > OpeningSlice)
                            break;
                    }
                    all.Current = current;
                    all.ProjectRead();
                });
                await NextFrame();
            }
        }
        finally
        {
            openingMaps = false;
        }
        if (unsaid is { } note)
        {
            unsaid = null;
            maps?.Say(note, failed: true);
        }
        if (failed > 0 && ReferenceEquals(maps?.Project, of))
            maps!.Say(failed == 1 ? said : $"{failed} maps couldn't be opened: they're marked in the project", failed: true);
    }

    // Done once the view has drawn again: it's drawn when nothing else is asked of the thread, so waiting for a turn on it
    // alone would leave the view as it is until the last map. A view not drawing isn't waited for.
    private async Task NextFrame()
    {
        var drawn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Drawn(Rendering.ViewportRenderer renderer, float seconds) => drawn.TrySetResult();
        Viewport.Drawing += Drawn;
        await Task.WhenAny(drawn.Task, Task.Delay(FrameWait));
        Viewport.Drawing -= Drawn;
    }

    private void OpenProjectFile(ProjectFile file)
    {
        if (maps is not { Project: { } project } all)
            return;
        if (all.Files.FirstOrDefault(own => own.FromGame && own.File.Path == file.Path) is { } open)
        {
            open.Show();
            return;
        }
        if (project.IsElsewhere(file.Path))
        {
            all.Say($"{Path.GetFileName(file.Path)} isn't opened: it's on another computer than the project", failed: true);
            return;
        }
        // A map that couldn't be opened: once more, as it may have been put right.
        if (file.Kind == ProjectFileKind.Map)
        {
            project.Problems.Remove(file.Path);
            _ = OpenProjectMaps();
        }
        else if (MapsPanel.CanOpen(file) && bridge?.OpenProjectFile(file.Path, project.Folder) is { } problem)
        {
            all.Say(problem, failed: true);
        }
    }

    private void OpenFileMenu(ProjectFile file, Point at)
    {
        if (maps is not { Project: { } project } || bridge is not { } model)
            return;
        bool game = !project.Has(file.Path);
        OpenMenu(MapsPanel, at, ProjectFile.LeafOf(file.Path), game ? "from the game" : MapsPanel.PlaceIn(project, file), items =>
        {
            items.Item("arrow-right-to-line", "Open", () => OpenProjectFile(file), enabled: MapsPanel.CanOpen(file));
            items.Item("external-link", "Show in Explorer", () => Reveal(file.Path, select: true), enabled: !game && !project.IsElsewhere(file.Path));
            items.Item("copy", "Copy path", () => model.CopyWorldText(file.Path, "path"));
            if (file.Outside)
            {
                items.Separator();
                items.Item("x", "Take out of the project", () => _ = TakeOut(file.Path));
            }
        });
    }

    // The project's own menu, or that of the maps open that aren't its own.
    private void OpenRootMenu(RootLine root, Point at)
    {
        if (maps is not { } all || bridge is not { } model)
            return;
        HashSet<EditedMap> strays = [.. MapsPanel.Closable];
        EditedMap[] own = [.. all.Maps.Where(map => root.Project is null == strays.Contains(map))];
        bool shown = own.Any(map => !map.Hidden);
        string folder = root.Project?.Folder ?? "";
        OpenMenu(MapsPanel, at, root.Project?.Name ?? "Outside the project", root.Project is null ? own.Length == 1 ? "1 map" : $"{own.Length:N0} maps" : MapSaving.Shorten(folder, 40), items =>
        {
            items.Item("focus", "Go to it", () => FrameMaps(own), enabled: own.Any(map => map.Objects.Count + map.Parts.Count > 0));
            items.Item(shown ? "eye-off" : "eye", shown ? "Hide maps" : "Show maps", () => all.Together(() =>
            {
                foreach (EditedMap map in own)
                    all.Hide(map, shown);
            }), enabled: own.Length > 0);
            items.Separator();
            if (root.Project is null)
            {
                items.Item("copy-x", "Close all", () => _ = CloseMaps());
                return;
            }
            MapsPanel.AddNewFile(items, all);
            items.Item("link", "Add files…", () => _ = AddProjectFiles());
            items.Separator();
            MapsPanel.AddSaving(items, all);
            items.Separator();
            items.Item("external-link", "Show in Explorer", () => Reveal(folder, select: false));
            items.Item("copy", "Copy path", () => model.CopyWorldText(folder, "path"));
            items.Item("chevrons-down-up", "Collapse all", MapsPanel.CollapseAll);
            items.Separator();
            items.Item("settings", "Project settings…", () => _ = EditProject());
            MapsPanel.AddConverting(items, all);
            items.Item("x", "Close project", () => _ = CloseProject());
        });
    }

    // The camera at all there is in some maps.
    private void FrameMaps(IEnumerable<EditedMap> of)
    {
        MapBox[] boxes = [.. of.SelectMany(map => map.Objects.Select(placed => MapBox.Around(placed.Transform.Translation, placed.Item.Radius))
            .Concat(map.Parts.Select(map.BoxOf).OfType<MapBox>()))];
        if (boxes.Length == 0)
            return;
        MapBox box = boxes.Aggregate((all, each) => all.With(each));
        Frame((box.Min + box.Max) / 2, System.Numerics.Vector3.Distance(box.Min, box.Max) / 2, room: 1);
    }

    private void Reveal(string path, bool select)
    {
        try
        {
            ExplorerViewModel.RevealInExplorer(path, select);
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            maps?.Say($"Couldn't open Explorer: {error.Message}", failed: true);
        }
    }
}
