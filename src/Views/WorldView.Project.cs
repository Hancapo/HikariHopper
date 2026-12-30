using System.Diagnostics;
using Avalonia;
using Avalonia.Threading;
using HikariHopper.Core;
using HikariHopper.Infrastructure;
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

    private void SetUpProject()
    {
        MapsPanel.ProjectRequested += folder => _ = folder is null ? PickProject() : OpenProject(folder);
        MapsPanel.CloseProjectRequested += () => _ = CloseProject();
        MapsPanel.FileRequested += OpenProjectFile;
        MapsPanel.FileMenuRequested += OpenFileMenu;
        MapsPanel.RevealRequested += path => Reveal(path, select: false);
    }

    // The project of the maps shown, followed as its folder changes: read again, as it may have changed unseen.
    private void ShowProjectOf(MapEdits? now)
    {
        if (!ReferenceEquals(watched, now?.Project))
        {
            if (watched is not null)
                watched.Stale -= OnProjectStale;
            watched = now?.Project;
            if (watched is not null)
                watched.Stale += OnProjectStale;
        }
        if (watched is not null && streamed is not null)
            _ = ReadProject();
    }

    private void OnProjectStale() => Dispatcher.UIThread.Post(() => _ = ReadProject());

    private async Task PickProject()
    {
        if (maps is not { } all)
            return;
        string? start = all.Project?.Folder ?? WorldToolSettings.Projects(all.Edition.Id).FirstOrDefault();
        if (await AppServices.Dialogs.PickFolderAsync("Open a mod's folder", start) is { Length: > 0 } folder && ReferenceEquals(maps, all))
            await OpenProject(folder);
    }

    /// <summary>
    /// Opens a mod's folder in the place of the one open, whose maps close first: with something not saved, as it's
    /// answered. Whether it did; the status bar says what stopped it.
    /// </summary>
    internal async Task<bool> OpenProject(string folder)
    {
        if (maps is not { } all || all.Edition.Game.Module.MapFormat(all.Edition) is not { } format)
            return false;
        Project opened;
        try
        {
            opened = await Project.Open(folder, format);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Serilog.Log.Error(error, "Couldn't open the project");
            all.Say($"Couldn't open {Path.GetFileName(Path.TrimEndingDirectorySeparator(folder))}: {error.Message}", failed: true);
            return false;
        }
        if (string.Equals(all.Project?.Folder, opened.Folder, StringComparison.OrdinalIgnoreCase))
        {
            opened.Dispose();
            await ReadProject();
            return true;
        }
        if (!ReferenceEquals(maps, all) || all.Project is not null && !await LetGo(all, all.Maps, "the project closes") || !ReferenceEquals(maps, all))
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
        ShowProjectOf(all);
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
                        string name = file.Name.ToLowerInvariant();
                        string problem = "Another map open has its name";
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
        OpenMenu(MapsPanel, at, Path.GetFileName(file.Path), MapsPanel.PlaceIn(project, file), items =>
        {
            items.Item("arrow-right-to-line", "Open", () => OpenProjectFile(file), MapsPanel.CanOpen(file));
            items.Item("external-link", "Show in Explorer", () => Reveal(file.Path, select: true));
            items.Item("copy", "Copy path", () => model.CopyWorldText(file.Path, "path"));
        });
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
