using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using HikariHopper.Core;
using HikariHopper.Views.Controls;

namespace HikariHopper.Views;

/// <summary>
/// The user's maps, down the world's left side: each with its objects under it, which a click picks in the world and a
/// double-click goes to; Ctrl and Shift pick several, and Ctrl+A all of a map's. A map's chevron or a click opens and closes it, and F2 renames it. The project's button, before
/// the filter, has the menu that saves them, makes another or opens a file, and a dot while something isn't saved.
/// With a mod's folder open (<see cref="Project"/>), its other files are listed too, each kind under its heading.
/// </summary>
internal sealed class MapsPanel : Border
{
    internal const double PanelWidth = 236;
    internal const double RowHeight = 24;

    private readonly ItemsControl list;
    private readonly SmoothScrolling wheel;
    private readonly AvaloniaList<PanelLine> lines = [];
    private readonly HashSet<EditedMap> closed = new(ReferenceEqualityComparer.Instance);
    // The kinds of file folded: what can't be opened starts so.
    private readonly HashSet<ProjectFileKind> folded = [ProjectFileKind.Other];
    // What the panel says with nothing in it: of no project, or of an empty one.
    private readonly StackPanel none, empty;
    private readonly StackPanel recent = new() { Margin = new Thickness(-8, 14, -8, 0) };
    // What's wrong with the name being typed, under its row and over those after it.
    private readonly Border problem;
    private readonly ScrollViewer scroller;
    // On the project's button, at its icon's corner: something isn't saved.
    private readonly Ellipse unsaved = new()
    {
        Width = 9,
        Height = 9,
        Margin = new Thickness(18, 4, 0, 0),
        Fill = Ui.Theme.Selection,
        Stroke = Ui.Theme.ChromeRaised,
        StrokeThickness = 1.5,
        HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Top,
        IsHitTestVisible = false,
        IsVisible = false,
    };

    private MapEdits? maps;

    // The line the keyboard is at, and the one a range picked with Shift starts from.
    private PanelLine? picked, anchor;

    // The objects picked, in the order they were; and whether the panel is the one picking them.
    private IReadOnlyList<PlacedObject> chosen = [];
    private readonly HashSet<PlacedObject> lit = new(ReferenceEqualityComparer.Instance);
    private bool picking;

    public MapsPanel()
    {
        Width = PanelWidth;
        Background = Ui.Theme.SidebarBg;
        ClipToBounds = true;
        Filter = new FlatTextField { Height = 28, LeadingIcon = "search", PlaceholderText = "Filter" };
        AutomationProperties.SetName(Filter, "Filter the maps' objects by name");
        ProjectButton = new ChromeToolButton { Width = 46, Height = 28, Raised = true, CornerRadius = Ui.Theme.ControlCorner };
        ThemedToolTip.Set(ProjectButton, "Project");
        AutomationProperties.SetName(ProjectButton, "Project");
        ProjectButton.Click += (_, _) => OpenProjectMenu();
        var box = new LucideIcon { IconName = "package", Width = 15, Height = 15, Weight = 1.6, Margin = new Thickness(9, 0, 0, 0), Stroke = Ui.Theme.Text };
        var arrow = new LucideIcon { IconName = "chevron-down", Width = 9, Height = 9, Weight = 1.6, Margin = new Thickness(0, 0, 8, 0), Stroke = Ui.Theme.TextDim, HorizontalAlignment = HorizontalAlignment.Right };
        box.HorizontalAlignment = HorizontalAlignment.Left;
        box.VerticalAlignment = arrow.VerticalAlignment = VerticalAlignment.Center;
        box.IsHitTestVisible = arrow.IsHitTestVisible = false;
        var project = new Panel { Margin = new Thickness(0, 0, 6, 0), Children = { ProjectButton, box, arrow, unsaved } };
        DockPanel.SetDock(project, Dock.Left);
        var top = new DockPanel { Margin = new Thickness(8), Children = { project, Filter } };
        DockPanel.SetDock(top, Dock.Top);
        list = new ItemsControl
        {
            Focusable = true,
            FocusAdorner = null,
            Background = Brushes.Transparent,
            Margin = new Thickness(6, 0),
            ItemsSource = lines,
            ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel()),
            ItemTemplate = new PanelRows(),
        };
        AutomationProperties.SetName(list, "Maps");
        scroller = new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Margin = new Thickness(0, 0, 0, 6),
            Content = list,
        };
        if (Application.Current?.TryGetResource("QuietScrollViewer", null, out object? theme) == true)
            scroller.Theme = (ControlTheme)theme!;
        wheel = SmoothScrolling.Attach(scroller);
        none = new StackPanel
        {
            Margin = new Thickness(14, 10),
            Spacing = 4,
            Children =
            {
                Said("No project open", Ui.Theme.Text),
                Said("Open a mod’s folder to work on everything in it, or just place an object to start.", Ui.Theme.TextDim),
                OpenFolder,
                recent,
            },
        };
        empty = new StackPanel
        {
            Margin = new Thickness(14, 10),
            Spacing = 4,
            Children =
            {
                Said("Nothing in it yet", Ui.Theme.TextRow),
                Said("Place an object from the Asset Browser: its map is saved in this folder.", Ui.Theme.TextDim),
            },
        };
        OpenFolder.Click += (_, _) => ProjectRequested?.Invoke(null);
        problem = new Border
        {
            IsVisible = false,
            IsHitTestVisible = false,
            Background = Ui.Theme.InsetBg,
            BorderBrush = Ui.Theme.Error,
            BorderThickness = new Thickness(1),
            CornerRadius = Ui.Theme.ItemCorner,
            Padding = new Thickness(8, 4),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock { FontFamily = Ui.Theme.UiFont, FontSize = Ui.Theme.SmallFontSize, Foreground = Ui.Theme.Text, TextWrapping = TextWrapping.Wrap },
        };
        scroller.ScrollChanged += (_, _) => PlaceProblem();
        Child = new DockPanel { Children = { top, new Panel { ClipToBounds = true, Children = { scroller, none, empty, problem } } } };
        Filter.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty)
                Fill();
        };
        Filter.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape)
                return;
            if (Filter.Text is { Length: > 0 })
                Filter.Text = "";
            else
                Left?.Invoke();
            e.Handled = true;
        };
        list.KeyDown += OnKey;
    }

    /// <summary>Objects were picked here, in place of what was.</summary>
    public event Action<IReadOnlyList<PlacedObject>>? Picked;

    /// <summary>An object was added to what's picked, or left out of it.</summary>
    public event Action<PlacedObject>? Toggled;

    /// <summary>Asks for what's picked to be gone to.</summary>
    public event Action? FrameRequested;

    /// <summary>Asks for objects to be taken out of their maps.</summary>
    public event Action<IReadOnlyList<PlacedObject>>? DeleteRequested;

    /// <summary>Asks for a map file to be opened.</summary>
    public event Action? OpenRequested;

    /// <summary>Asks for a mod's folder to be opened: this one, or null for one to pick.</summary>
    public event Action<string?>? ProjectRequested;

    /// <summary>Asks for the project to be closed.</summary>
    public event Action? CloseProjectRequested;

    /// <summary>Asks for files from outside the project's folder to be picked for it.</summary>
    public event Action? AddFilesRequested;

    /// <summary>Asks for the project's settings.</summary>
    public event Action? SettingsRequested;

    /// <summary>Asks for a file of the project's to be opened.</summary>
    public event Action<ProjectFile>? FileRequested;

    /// <summary>Asks for a file's menu at a point of the panel.</summary>
    public event Action<ProjectFile, Point>? FileMenuRequested;

    /// <summary>Asks for a folder to be opened in Explorer.</summary>
    public event Action<string>? RevealRequested;

    /// <summary>Asks for a map's menu, or with an object that object's, at a point of the panel.</summary>
    public event Action<MapLine, Point>? MenuRequested;

    /// <summary>Escape: the keyboard goes back to the world.</summary>
    public event Action? Left;

    /// <summary>The filter's field.</summary>
    internal FlatTextField Filter { get; }

    /// <summary>The button of the project's menu.</summary>
    internal ChromeToolButton ProjectButton { get; }

    /// <summary>Whether the project's button says something isn't saved.</summary>
    internal bool Dotted => unsaved.IsVisible;

    /// <summary>What opens a mod's folder, with none open.</summary>
    internal ChromeToolButton OpenFolder { get; } = new()
    {
        Text = "Open a folder…",
        Primary = true,
        Height = 28,
        Width = 124,
        Margin = new Thickness(0, 8, 0, 0),
        HorizontalAlignment = HorizontalAlignment.Left,
        CornerRadius = Ui.Theme.ControlCorner,
    };

    /// <summary>The maps' and their objects' lines shown, from the top.</summary>
    internal IReadOnlyList<MapLine> Lines => [.. lines.OfType<MapLine>()];

    /// <summary>Every line shown, from the top.</summary>
    internal IReadOnlyList<PanelLine> Shown => lines;

    /// <summary>What it says with no project open and no maps; for tests.</summary>
    internal bool Invites => none.IsVisible;

    /// <summary>The rows drawn; for tests.</summary>
    internal IEnumerable<MapRow> Rows => list.GetRealizedContainers().OrderBy(list.IndexFromContainer).OfType<ContentPresenter>()
        .Select(place => place.Child).OfType<MapRow>();

    /// <summary>The objects lit, in the order they were picked.</summary>
    internal IReadOnlyList<PlacedObject> Chosen => chosen;

    /// <summary>The map whose name is being typed.</summary>
    internal EditedMap? Renaming { get; private set; }

    /// <summary>The maps it shows.</summary>
    public MapEdits? Maps
    {
        get => maps;
        set
        {
            if (ReferenceEquals(maps, value))
                return;
            if (maps is not null)
                maps.Changed -= Fill;
            maps = value;
            if (maps is not null)
                maps.Changed += Fill;
            Renaming = null;
            picked = anchor = null;
            Choose([]);
            Fill();
        }
    }

    /// <summary>The objects lit, as they're picked in the world: the last one's map opened and it brought into sight.</summary>
    public void Show(IReadOnlyList<PlacedObject> objects)
    {
        if (objects.SequenceEqual(chosen))
            return;
        Choose(objects);
        if (picking)
        {
            Refresh();
            return;
        }
        if (objects.Count == 0)
        {
            // A map picked here stays so.
            if (picked is MapLine { Object: not null })
                picked = anchor = null;
            Refresh();
            return;
        }
        if (objects[^1] is not { Map: { } map } last || maps?.Maps.Contains(map) != true)
            return;
        if (closed.Remove(map) | folded.Remove(ProjectFileKind.Map))
            Fill();
        var line = new MapLine(map, last);
        anchor = line;
        Select(line);
    }

    private void Choose(IReadOnlyList<PlacedObject> objects)
    {
        chosen = objects;
        lit.Clear();
        lit.UnionWith(objects);
    }

    private bool Filtering => Filter.Text?.Trim() is { Length: > 0 };

    internal bool IsOpen(EditedMap map) => !map.Hidden && (Filtering || !closed.Contains(map));

    internal bool IsOpen(ProjectFileKind kind) => Filtering || !folded.Contains(kind);

    /// <summary>What a kind of file is called, over those there are.</summary>
    internal static string NameOf(ProjectFileKind kind) => kind switch
    {
        ProjectFileKind.Map => "Maps",
        ProjectFileKind.ObjectTypes => "Object types",
        ProjectFileKind.Model => "Models",
        ProjectFileKind.Textures => "Textures",
        ProjectFileKind.Collision => "Collisions",
        ProjectFileKind.Navmesh => "Navmeshes",
        _ => "Other files",
    };

    internal static string IconOf(ProjectFile file) => file.Kind switch
    {
        ProjectFileKind.Map => "map",
        ProjectFileKind.ObjectTypes => "list-tree",
        ProjectFileKind.Model => "component",
        ProjectFileKind.Textures => "image",
        ProjectFileKind.Collision => "shape-mesh",
        ProjectFileKind.Navmesh => "route",
        _ => CanOpen(file) ? "file-text" : "file",
    };

    /// <summary>Whether a file opens in a tab, or is a map to open once more.</summary>
    internal static bool CanOpen(ProjectFile file) => file.Kind == ProjectFileKind.Map || ViewModels.ExplorerViewModel.KindOf(System.IO.Path.GetFileName(file.Path)) is not null;

    /// <summary>The folder of the project a file is in, as its menu says it.</summary>
    internal static string PlaceIn(Project project, ProjectFile file) =>
        System.IO.Path.GetRelativePath(project.Folder, System.IO.Path.GetDirectoryName(file.Path)!) is var place and not "." ? $"in {ViewModels.MapSaving.Shorten(place, 50)}" : $"in {project.FolderName}";

    private static TextBlock Said(string text, IBrush ink) =>
        new() { Text = text, FontFamily = Ui.Theme.UiFont, FontSize = Ui.Theme.FontSize, Foreground = ink, TextWrapping = TextWrapping.Wrap };

    // The lines as the maps now are; those that stay keep their rows.
    private void Fill()
    {
        string filter = Filter.Text?.Trim() ?? "";
        var now = new List<PanelLine>();
        int count = 0;
        // Each kind has a heading once there's more than one.
        HashSet<string> open = new((maps?.Maps ?? []).Select(map => map.File).OfType<string>(), StringComparer.OrdinalIgnoreCase);
        ProjectFile[] files = [.. (maps?.Project?.Files ?? []).Where(file => !open.Contains(file.Path))];
        bool headed = files.Any(file => file.Kind != ProjectFileKind.Map);
        bool listed = !headed || IsOpen(ProjectFileKind.Map);
        foreach (EditedMap map in maps?.Maps ?? [])
        {
            IEnumerable<PlacedObject> found = map.Objects;
            if (filter.Length > 0)
            {
                found = found.Where(placed => placed.Item.Name.Contains(filter, StringComparison.OrdinalIgnoreCase));
                if (!found.Any() && !map.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
                    continue;
            }
            count++;
            if (!listed)
                continue;
            now.Add(new MapLine(map, null));
            if (IsOpen(map))
                now.AddRange(found.Select(placed => new MapLine(map, placed)));
        }
        foreach (var kind in files.Where(file => file.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)).GroupBy(file => file.Kind))
        {
            if (kind.Key == ProjectFileKind.Map)
            {
                // Those that couldn't be opened, after the others.
                count += kind.Count();
                if (listed)
                    now.AddRange(kind.Select(file => new FileLine(file)));
                continue;
            }
            now.Add(new KindLine(kind.Key, kind.Count()));
            if (IsOpen(kind.Key))
                now.AddRange(kind.Select(file => new FileLine(file)));
        }
        if (headed && count > 0)
            now.Insert(0, new KindLine(ProjectFileKind.Map, count));
        if (!now.SequenceEqual(lines))
        {
            // Only what changed between the lines that stay at the top and at the foot.
            int top = 0, foot = 0, least = Math.Min(now.Count, lines.Count);
            while (top < least && now[top] == lines[top])
                top++;
            while (foot < least - top && now[^(foot + 1)] == lines[lines.Count - foot - 1])
                foot++;
            if (lines.Count - foot > top)
                lines.RemoveRange(top, lines.Count - foot - top);
            if (now.Count - foot > top)
                lines.InsertRange(top, now[top..(now.Count - foot)]);
        }
        if (Renaming is { } renaming && maps?.Maps.Contains(renaming) != true)
            Renaming = null;
        if (picked is not null && !There(picked))
            picked = null;
        if (anchor is not null && !There(anchor))
            anchor = null;
        if (chosen.Any(placed => placed.Map is not { } map || maps?.Maps.Contains(map) != true))
            Choose([.. chosen.Where(placed => placed.Map is { } map && maps?.Maps.Contains(map) == true)]);
        bool nothing = maps is null or { Maps.Count: 0 };
        none.IsVisible = nothing && maps?.Project is null;
        empty.IsVisible = nothing && maps?.Project is { Files.Count: 0 };
        if (none.IsVisible)
            ShowRecent();
        unsaved.IsVisible = maps is { Unsaved: > 0 };
        Refresh();

        bool There(PanelLine line) => line is MapLine own ? maps?.Maps.Contains(own.Map) == true && (own.Object is null || ReferenceEquals(own.Object.Map, own.Map)) : lines.Contains(line);
    }

    // The mods' folders opened before, a click away.
    private void ShowRecent()
    {
        IReadOnlyList<string> folders = maps is null ? [] : WorldToolSettings.Projects(maps.Edition.Id);
        if (folders.SequenceEqual(recentShown))
            return;
        recentShown = folders;
        recent.Children.Clear();
        if (folders.Count == 0)
            return;
        TextBlock heading = Said("Recent", Ui.Theme.TextDim);
        heading.Margin = new Thickness(8, 0, 0, 4);
        recent.Children.Add(heading);
        foreach (string folder in folders)
        {
            var row = new PartsPanel.MenuRowItem("package", Project.NameOf(folder), "");
            ThemedToolTip.Set(row, folder);
            row.Triggered += () => ProjectRequested?.Invoke(folder);
            recent.Children.Add(row);
        }
    }

    private IReadOnlyList<string> recentShown = [];

    /// <summary>The folders offered with no project open; for tests.</summary>
    internal IReadOnlyList<string> Recent => none.IsVisible ? recentShown : [];

    internal bool IsPicked(PanelLine line) => line is MapLine { Object: { } placed } ? lit.Contains(placed) : line == picked;

    private void Select(PanelLine line)
    {
        picked = line;
        int at = lines.IndexOf(line);
        if (at >= 0)
            wheel.EnsureVisible(at * RowHeight, (at + 1) * RowHeight);
        Refresh();
    }

    /// <summary>Picks a line: its object in the world, or its map to place in.</summary>
    internal void Pick(MapLine line)
    {
        anchor = line;
        PickAll(line.Object is { } placed ? [placed] : [], line);
    }

    // Picks objects, the keyboard at a line. With none, a map's picked, and what is in the world stays so.
    private void PickAll(IReadOnlyList<PlacedObject> objects, MapLine at)
    {
        Choose(objects);
        Select(at);
        if (objects.Count > 0)
            Lead(() => Picked?.Invoke(objects));
        if (maps is not null)
            maps.Current = at.Map;
    }

    // Has the world pick what was picked here, which it then shows without going to it.
    private void Lead(Action pick)
    {
        picking = true;
        try
        {
            pick();
        }
        finally
        {
            picking = false;
        }
    }

    // The objects from where the range starts to a line, the line's last.
    private void PickTo(MapLine line)
    {
        int from = anchor is null ? -1 : lines.IndexOf(anchor), to = lines.IndexOf(line);
        if (from < 0 || to < 0)
        {
            Pick(line);
            return;
        }
        PlacedObject[] range = [.. lines.Skip(Math.Min(from, to)).Take(Math.Abs(to - from) + 1).OfType<MapLine>().Select(within => within.Object).OfType<PlacedObject>()];
        if (to < from)
            Array.Reverse(range);
        PickAll(range, line);
    }

    /// <summary>A click on a line, on its chevron, or its second; with Ctrl it adds or leaves out the line, with Shift those to it.</summary>
    internal void Click(MapLine line, bool chevron, bool twice, KeyModifiers keys = KeyModifiers.None)
    {
        list.Focus();
        if (line.Object is { } placed)
        {
            if (keys.HasFlag(KeyModifiers.Shift))
            {
                PickTo(line);
            }
            else if (keys.HasFlag(KeyModifiers.Control))
            {
                anchor = line;
                Select(line);
                Lead(() => Toggled?.Invoke(placed));
            }
            else
            {
                Pick(line);
                if (twice)
                    FrameRequested?.Invoke();
            }
            return;
        }
        if (chevron)
        {
            Toggle(line.Map);
            return;
        }
        Pick(line);
        if (twice)
            Rename(line.Map);
    }

    /// <summary>A click on a heading folds its files or lists them; on a file, opens it.</summary>
    internal void Click(PanelLine line)
    {
        list.Focus();
        GoTo(line);
        Open(line);
    }

    // The keyboard at a line, what's picked in the world left as it is but for another object's.
    private void GoTo(PanelLine line)
    {
        if (line is MapLine own)
        {
            Pick(own);
            return;
        }
        anchor = null;
        Choose([]);
        Select(line);
    }

    // What Enter, or a click, does to a line that isn't a map's.
    private void Open(PanelLine? line)
    {
        if (line is KindLine { Kind: var kind })
        {
            if (!folded.Remove(kind))
                folded.Add(kind);
            Fill();
        }
        else if (line is FileLine { File: var file } && CanOpen(file))
        {
            FileRequested?.Invoke(file);
        }
    }

    private void Toggle(EditedMap map)
    {
        if (!closed.Remove(map))
            closed.Add(map);
        Fill();
    }

    /// <summary>Shows a map with only its name, its objects a click away: one opened can have thousands.</summary>
    /// <param name="fill">Not for one whose line comes with what's told next.</param>
    internal void Fold(EditedMap map, bool fill = true)
    {
        if (closed.Add(map) && fill)
            Fill();
    }

    internal void OpenMenu(FileLine line, Point at)
    {
        GoTo(line);
        FileMenuRequested?.Invoke(line.File, at);
    }

    internal void OpenMenu(MapLine line, Point at)
    {
        if (!IsPicked(line))
            Pick(line);
        MenuRequested?.Invoke(line, at);
    }

    /// <summary>The project's menu, while it's open.</summary>
    internal DropdownWindow? ProjectMenu { get; private set; }

    // What saves everything, with how much there is to save, then what brings more into the project.
    private void OpenProjectMenu()
    {
        if (ProjectMenu is not null || maps is not { } all)
        {
            ProjectMenu?.Close();
            return;
        }
        Project? project = all.Project;
        var rows = new StackPanel { Margin = Ui.Theme.MenuInset, MinWidth = 210 };
        if (project is not null)
        {
            rows.Children.Add(WorldView.MenuHeader(project.Name, ViewModels.MapSaving.Shorten(project.Folder, 40)));
            rows.Children.Add(new RetroMenuSeparator());
        }
        Row("save", "Save all", () => _ = SaveMapsDialog.Save(this, all, direct: true), all.Unsaved > 0 ? $"{all.Unsaved} changed" : "", all.Unsaved > 0);
        Row("folder-output", "Save to folder…", () => _ = SaveMapsDialog.Save(this, all, direct: false), "", all.Unsaved > 0);
        rows.Children.Add(new RetroMenuSeparator());
        Row("plus", "New map", NewMap);
        if (project is null)
            Row("map", "Open a map…", () => OpenRequested?.Invoke());
        else
            Row("link", "Add files from elsewhere…", () => AddFilesRequested?.Invoke());
        if (project is not null)
            Row("external-link", "Show in Explorer", () => RevealRequested?.Invoke(project.Folder));
        rows.Children.Add(new RetroMenuSeparator());
        Row("folder-open", "Open a folder…", () => ProjectRequested?.Invoke(null));
        foreach (string folder in WorldToolSettings.Projects(all.Edition.Id).Where(folder => !string.Equals(folder, project?.Folder, StringComparison.OrdinalIgnoreCase)).Take(3))
            Row("clock", Project.NameOf(folder), () => ProjectRequested?.Invoke(folder));
        if (project is not null)
            Row("settings", "Project settings…", () => SettingsRequested?.Invoke());
        if (project is not null)
            Row("x", "Close project", () => CloseProjectRequested?.Invoke());
        ProjectMenu = DropdownWindow.OpenUnder(ProjectButton, rows, 4, left: true);
        if (ProjectMenu is not null)
            ProjectMenu.Closed += (_, _) => ProjectMenu = null;

        void Row(string icon, string text, Action action, string note = "", bool can = true)
        {
            var row = new PartsPanel.MenuRowItem(icon, text, note) { IsEnabled = can };
            row.Triggered += () =>
            {
                ProjectMenu?.Close();
                action();
            };
            rows.Children.Add(row);
        }
    }

    /// <summary>Makes a map, its name ready to be typed over.</summary>
    internal void NewMap()
    {
        if (maps?.New() is { } map)
            Rename(map);
    }

    /// <summary>Has a map's name typed in its row.</summary>
    internal void Rename(EditedMap map)
    {
        // One opened keeps the name the game knows it by.
        if (map.Data is not null)
            return;
        Filter.Text = "";
        if (folded.Remove(ProjectFileKind.Map))
            Fill();
        var named = new MapLine(map, null);
        // Gone to at once: a row still scrolling into sight is another line's before it's this one's, and its field goes with it.
        UpdateLayout();
        double top = lines.IndexOf(named) * RowHeight, least = top + RowHeight - scroller.Viewport.Height;
        if (scroller.Offset.Y > top || scroller.Offset.Y < least)
            scroller.Offset = new Vector(0, Math.Max(0, scroller.Offset.Y > top ? top : least));
        UpdateLayout();
        Renaming = map;
        Select(named);
        // The row's field, once it's there.
        Dispatcher.UIThread.Post(() => Rows.FirstOrDefault(row => row.Line is { Object: null } line && line.Map == map)?.FocusName(), DispatcherPriority.Loaded);
    }

    /// <summary>
    /// The name typed is done with: with <paramref name="keep"/> the map's, if it can be, and back to what it was if not.
    /// While it can't be, Enter leaves it to be put right.
    /// </summary>
    internal bool EndRename(string name, bool keep, bool insist)
    {
        if (Renaming is not { } map || maps is null)
            return true;
        name = name.Trim().ToLowerInvariant().Replace(' ', '_');
        if (keep && insist && maps.NameProblem(map, name) is not null)
            return false;
        Renaming = null;
        if (keep)
            maps.Rename(map, name, fileToo: true);
        Refresh();
        if (insist || !keep)
            list.Focus();
        return true;
    }

    internal string? NameProblem(string name) => Renaming is { } map ? maps?.NameProblem(map, name.Trim().ToLowerInvariant().Replace(' ', '_')) : null;

    /// <summary>What's said to be wrong with the name being typed; null for nothing.</summary>
    internal string? ProblemSaid => problem.IsVisible ? ((TextBlock)problem.Child!).Text : null;

    /// <summary>Says what's wrong with the name being typed, or nothing when it can be the map's.</summary>
    internal void Say(string? wrong)
    {
        problem.IsVisible = wrong is not null;
        ((TextBlock)problem.Child!).Text = wrong ?? "";
        PlaceProblem();
    }

    // Under the row, or over it where there's no room below.
    private void PlaceProblem()
    {
        if (!problem.IsVisible)
            return;
        double top = lines.TakeWhile(line => line is not MapLine { Object: null } own || own.Map != Renaming).Count() * RowHeight - scroller.Offset.Y;
        problem.Measure(new Size(PanelWidth - 12, double.PositiveInfinity));
        double height = problem.DesiredSize.Height - problem.Margin.Top, under = top + RowHeight + 3;
        problem.Margin = new Thickness(6, under + height <= scroller.Bounds.Height ? under : top - height - 3, 6, 0);
    }

    private void Refresh()
    {
        if (Renaming is null)
            Say(null);
        foreach (Control? row in list.GetRealizedContainers().OfType<ContentPresenter>().Select(place => place.Child))
            if (row is MapRow map)
                map.Refresh();
            else if (row is KindRow kind)
                kind.Refresh();
            else
                (row as FileRow)?.Refresh();
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Source is TextBox || lines.Count == 0)
            return;
        int at = picked is null ? -1 : lines.IndexOf(picked);
        void go(PanelLine line)
        {
            if (line is MapLine own && e.KeyModifiers.HasFlag(KeyModifiers.Shift))
                PickTo(own);
            else
                GoTo(line);
        }
        switch (e.Key)
        {
            case Key.A when e.KeyModifiers == KeyModifiers.Control:
                EditedMap? all = (picked as MapLine)?.Map ?? maps?.Current;
                // A map folded is opened, for what's picked to be seen.
                if (all is not null && closed.Remove(all))
                    Fill();
                MapLine[] own = [.. lines.OfType<MapLine>().Where(line => line.Object is not null && line.Map == all)];
                if (own.Length > 0)
                {
                    anchor = own[0];
                    PickAll([.. own.Select(line => line.Object!)], picked is MapLine { Object: not null } here ? here : own[0]);
                }
                break;
            case Key.Up:
                go(lines[Math.Max(0, at - 1)]);
                break;
            case Key.Down:
                go(lines[Math.Min(lines.Count - 1, at + 1)]);
                break;
            case Key.Home:
                go(lines[0]);
                break;
            case Key.End:
                go(lines[^1]);
                break;
            case Key.Right when picked is MapLine { Object: null, Map: { Hidden: false } map } && !IsOpen(map):
                Toggle(map);
                break;
            case Key.Left when picked is MapLine { Object: null } line && IsOpen(line.Map):
                Toggle(line.Map);
                break;
            case Key.Left when picked is MapLine { Object: not null } line:
                Pick(line with { Object = null });
                break;
            case Key.Right when picked is KindLine line && !IsOpen(line.Kind):
            case Key.Left when picked is KindLine kind && IsOpen(kind.Kind):
                Open(picked);
                break;
            case Key.Enter when picked is KindLine or FileLine:
                Open(picked);
                break;
            case Key.Left or Key.Right:
                break;
            case Key.Enter when chosen.Count > 0:
                FrameRequested?.Invoke();
                break;
            case Key.Delete when chosen.Count > 0:
                DeleteRequested?.Invoke(chosen);
                break;
            case Key.F2 when picked is MapLine line:
                Rename(line.Map);
                break;
            case Key.Escape:
                Left?.Invoke();
                break;
            default:
                return;
        }
        e.Handled = true;
    }
}

/// <summary>A row of the panel of maps: a map's name, whether it's changed and how many objects are in it; or an object's name.</summary>
internal sealed class MapRow : Border
{
    private const double ChevronCell = 20;

    private readonly LucideIcon chevron = new() { Width = 11, Height = 11, Weight = 1.6, Stroke = Ui.Theme.TextDim, IsHitTestVisible = false };

    private readonly LucideIcon icon = new() { Width = 13, Height = 13, Weight = 1.6, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center };

    private readonly TextBlock label = new()
    {
        FontFamily = Ui.Theme.MonoFont,
        FontSize = Ui.Theme.SmallFontSize,
        TextTrimming = Ui.Theme.NameTrimming,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(8, 0),
    };

    private readonly TextBlock count = new()
    {
        FontFamily = Ui.Theme.MonoFont,
        FontSize = Ui.Theme.SmallFontSize,
        Foreground = Ui.Theme.TextFaint,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(0, 0, 7, 0),
    };

    // Hides the map, or shows it again: there under the pointer, and for as long as it's hidden.
    private readonly LucideIcon eye = new() { Width = 13, Height = 13, Weight = 1.6, IsHitTestVisible = false };
    private readonly Border eyeCell = new() { Width = 21, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand), IsVisible = false };

    // One from outside the project's folder.
    private readonly LucideIcon link = new() { IconName = "link", Width = 12, Height = 12, Weight = 1.6, Stroke = Ui.Theme.TextDim, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center, IsVisible = false, IsHitTestVisible = false };

    private readonly Ellipse dot = new() { Width = 6, Height = 6, Fill = Ui.Theme.Text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };

    private readonly Panel cell;
    private FlatTextField? name;

    public MapRow()
    {
        Height = MapsPanel.RowHeight;
        BorderThickness = new Thickness(1);
        CornerRadius = Ui.Theme.ItemCorner;
        cell = new Panel { Width = ChevronCell, Children = { chevron } };
        DockPanel.SetDock(cell, Dock.Left);
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(count, Dock.Right);
        DockPanel.SetDock(dot, Dock.Right);
        DockPanel.SetDock(eyeCell, Dock.Right);
        DockPanel.SetDock(link, Dock.Right);
        eyeCell.Child = eye;
        eyeCell.PointerPressed += (_, e) =>
        {
            if (Line is not { } line || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                return;
            Maps?.Maps?.Hide(line.Map, !line.Map.Hidden);
            e.Handled = true;
        };
        Child = new DockPanel { Children = { cell, icon, count, eyeCell, link, dot, new Panel { Children = { label } } } };
        ThemedToolTip.Set(dot, "Not saved");
        PointerPressed += (_, e) =>
        {
            if (Line is not { } line || name is not null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                return;
            Maps?.Click(line, line.Object is null && e.GetPosition(cell).X < ChevronCell, e.ClickCount == 2, e.KeyModifiers);
            e.Handled = true;
        };
        PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton != MouseButton.Right || Line is not { } line || Maps is not { } maps)
                return;
            maps.OpenMenu(line, e.GetPosition(maps));
            e.Handled = true;
        };
        Refresh();
    }

    /// <summary>The line it shows: its DataContext, which another takes the place of as the maps scroll.</summary>
    public MapLine? Line => DataContext as MapLine;

    /// <summary>The field its name is typed in, while it is.</summary>
    internal FlatTextField? Field => name;

    /// <summary>Whether it's marked as not saved.</summary>
    internal bool Dotted => dot.IsVisible;

    private MapsPanel? Maps => this.FindAncestorOfType<MapsPanel>();

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsPointerOverProperty)
            Refresh();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Refresh();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Refresh();
    }

    internal void FocusName()
    {
        name?.Focus();
        name?.SelectAll();
    }

    internal void Refresh()
    {
        if (Line is not { } line)
            return;
        MapsPanel? maps = Maps;
        bool picked = maps?.IsPicked(line) == true, map = line.Object is null, typing = map && maps?.Renaming == line.Map;
        bool hidden = line.Map.Hidden;
        chevron.IsVisible = map && line.Map.Objects.Count > 0 && !hidden;
        eyeCell.IsVisible = map && !typing && (hidden || IsPointerOver);
        link.IsVisible = map && !typing && maps?.Maps?.Project?.IsOutside(line.Map.File) == true;
        eye.IconName = hidden ? "eye-off" : "eye";
        eye.Stroke = Ui.Theme.TextDim;
        AutomationProperties.SetName(eyeCell, hidden ? "Show" : "Hide");
        chevron.IconName = maps?.IsOpen(line.Map) == true ? "chevron-down" : "chevron-right";
        cell.Margin = new Thickness(map ? 0 : 12, 0, 0, 0);
        icon.IconName = map ? "map" : "box";
        icon.Stroke = picked ? Ui.Theme.Text : Ui.Theme.TextDim;
        label.Text = map ? line.Map.Name : line.Object!.Item.Name;
        label.FontWeight = map ? FontWeight.SemiBold : FontWeight.Normal;
        label.Foreground = hidden && !picked ? Ui.Theme.TextDim : picked || map ? Ui.Theme.Text : Ui.Theme.TextRow;
        count.IsVisible = map && !typing;
        count.Text = line.Map.Objects.Count.ToString("N0", CultureInfo.CurrentCulture);
        dot.IsVisible = map && line.Map.Changed && !typing;
        AutomationProperties.SetName(this, label.Text);
        ShowName(typing);
        // While its name is typed, the row is the field.
        Background = typing ? Ui.Theme.InsetBg : picked ? Ui.Theme.SelectionWash : IsPointerOver ? Ui.Theme.HoverChrome : Brushes.Transparent;
        BorderBrush = typing ? name!.Invalid ? Ui.Theme.Error : Ui.Theme.Accent : picked ? Ui.Theme.SelectionRing : Brushes.Transparent;
    }

    // The field in the place of the name, its text just where that was, while it's typed.
    private void ShowName(bool shown)
    {
        if (shown == name is not null)
            return;
        var room = (Panel)label.Parent!;
        label.IsVisible = !shown;
        if (!shown)
        {
            room.Children.Remove(name!);
            name = null;
            return;
        }
        var field = name = new FlatTextField
        {
            Bare = true,
            Height = 22,
            Margin = label.Margin,
            FontWeight = label.FontWeight,
            FontFamily = Ui.Theme.MonoFont,
            FontSize = Ui.Theme.SmallFontSize,
            VerticalAlignment = VerticalAlignment.Center,
            Text = Line!.Map.Name,
        };
        AutomationProperties.SetName(field, "Map name");
        field.PropertyChanged += (_, e) =>
        {
            if (e.Property != TextBox.TextProperty)
                return;
            string? problem = Maps?.NameProblem(field.Text ?? "");
            field.Invalid = problem is not null;
            Maps?.Say(problem);
            Refresh();
        };
        field.KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Escape))
                return;
            Maps?.EndRename(field.Text ?? "", keep: e.Key == Key.Enter, insist: true);
            e.Handled = true;
        };
        field.LostFocus += (_, _) =>
        {
            if (ReferenceEquals(name, field))
                Maps?.EndRename(field.Text ?? "", keep: true, insist: false);
        };
        room.Children.Add(field);
    }
}
