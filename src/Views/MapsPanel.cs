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
using Hikari;
using HikariHopper.Core;

namespace HikariHopper.Views;

/// <summary>
/// The user's maps, down the world's left side: each with what's in it under it, whose objects a click picks in the world and a
/// double-click goes to; Ctrl and Shift pick several, and Ctrl+A all of a map's. A map's chevron or a click opens and closes it, and F2 renames it. The project's button, before
/// the filter, has the menu that saves them, makes another or opens a file, and a dot while something isn't saved.
/// With a mod's folder open (<see cref="Project"/>), its files are under it, each kind under its heading, and the maps
/// that aren't its own after them.
/// </summary>
internal sealed class MapsPanel : Border
{
    internal const double PanelWidth = 250;
    internal const double RowHeight = Hikari.Theme.PanelRowHeight;

    /// <summary>How far in from its indent a row's icon is, past the chevron it has or not.</summary>
    internal const double Leaf = 16;

    private readonly ItemsControl list;
    private readonly SmoothScrolling wheel;
    private readonly AvaloniaList<PanelLine> lines = [];
    // How many each heading has under it.
    private readonly Dictionary<PanelLine, int> counts = [];
    // The kinds of thing in maps listed before, and how many of one make it start folded.
    private readonly HashSet<PanelLine> listed = [];
    private const int ManyLines = 50;
    // The lines whose own aren't shown: files the game doesn't read start so.
    private readonly HashSet<PanelLine> folded = [new KindLine(ProjectFileKind.Other)];
    // What the panel says with nothing in it: of no project, or of an empty one.
    private readonly StackPanel none, empty;

    // Whose projects are listed while none is open.
    private MapEdits? offered;
    // What's wrong with the name being typed, under its row and over those after it.
    private readonly Border problem;
    private readonly ScrollViewer scroller;
    // On the project's button, at its icon's corner: something isn't saved.
    private readonly Ellipse unsaved = new()
    {
        Width = 9,
        Height = 9,
        Margin = new Thickness(18, 4, 0, 0),
        Fill = Hikari.Theme.Selection,
        Stroke = Hikari.Theme.ChromeRaised,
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
        Background = Hikari.Theme.SidebarBg;
        ClipToBounds = true;
        Filter = new FlatTextField { Height = Hikari.Theme.ButtonHeight, LeadingIcon = "search", PlaceholderText = "Filter" };
        AutomationProperties.SetName(Filter, "Filter the maps' objects by name");
        ProjectButton = new ChromeToolButton { Width = 46, Height = Hikari.Theme.ButtonHeight, Raised = true, CornerRadius = Hikari.Theme.ControlCorner };
        ThemedToolTip.Set(ProjectButton, "Project");
        AutomationProperties.SetName(ProjectButton, "Project");
        ProjectButton.Click += (_, _) => OpenProjectMenu();
        var box = new LucideIcon { IconName = "package", Width = 15, Height = 15, Weight = 1.6, Margin = new Thickness(9, 0, 0, 0), Stroke = Hikari.Theme.Text };
        var arrow = new LucideIcon { IconName = "chevron-down", Width = 9, Height = 9, Weight = 1.6, Margin = new Thickness(0, 0, 8, 0), Stroke = Hikari.Theme.TextDim, HorizontalAlignment = HorizontalAlignment.Right };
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
            // Its rows in line with the list's.
            Margin = new Thickness(6, 2),
        };
        empty = new StackPanel
        {
            // Under the folder's own row.
            Margin = new Thickness(14, 10 + RowHeight, 14, 10),
            Spacing = 4,
            Children =
            {
                Said("Nothing in it yet", Hikari.Theme.TextRow),
                Said("Place an object from the Asset Browser: its map is saved in this folder.", Hikari.Theme.TextDim),
            },
        };
        problem = new Border
        {
            IsVisible = false,
            IsHitTestVisible = false,
            Background = Hikari.Theme.InsetBg,
            BorderBrush = Hikari.Theme.Error,
            BorderThickness = new Thickness(1),
            CornerRadius = Hikari.Theme.ItemCorner,
            Padding = new Thickness(8, 4),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock { FontFamily = Hikari.Theme.UiFont, FontSize = Hikari.Theme.SmallFontSize, Foreground = Hikari.Theme.Text, TextWrapping = TextWrapping.Wrap },
        };
        scroller.ScrollChanged += (_, _) => PlaceProblem();
        Child = new DockPanel { Children = { top, new Panel { ClipToBounds = true, Children = { scroller, none, empty, problem } } } };
        PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty)
                ListRecent(Filter.Text?.Trim() ?? "");
        };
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

    /// <summary>A map was picked here, or something in one that isn't an object.</summary>
    public event Action? MapPicked;

    /// <summary>Asks for something in a map to be taken out of it.</summary>
    public event Action<EditedMap, MapPart>? PartDeleteRequested;

    /// <summary>Asks for the menu of something in a map, at a point of the panel.</summary>
    public event Action<PartLine, Point>? PartMenuRequested;

    /// <summary>What's picked here is another line.</summary>
    public event Action? Moved;

    /// <summary>An object was added to what's picked, or left out of it.</summary>
    public event Action<PlacedObject>? Toggled;

    /// <summary>Asks for what's picked to be gone to.</summary>
    public event Action? FrameRequested;

    /// <summary>Asks for objects to be taken out of their maps.</summary>
    public event Action<IReadOnlyList<PlacedObject>>? DeleteRequested;

    /// <summary>Asks for a map file to be opened.</summary>
    public event Action? OpenRequested;

    /// <summary>Asks for a mod's folder to be opened.</summary>
    public event Action<string>? ProjectRequested;

    /// <summary>Asks for a project to be picked and opened: by its folder, or by its own file.</summary>
    public event Action<bool>? PickProjectRequested;

    /// <summary>Asks for the project to be closed.</summary>
    public event Action? CloseProjectRequested;

    /// <summary>Asks for a project to be made, and opened.</summary>
    public event Action? NewProjectRequested;

    /// <summary>Asks for every map there is to close (<see cref="Closable"/>) to be.</summary>
    public event Action? CloseAllRequested;

    /// <summary>Asks for files from outside the project's folder to be picked for it.</summary>
    public event Action? AddFilesRequested;

    /// <summary>Asks for the project's settings.</summary>
    public event Action? SettingsRequested;

    /// <summary>The project is to be made for the other edition of its game.</summary>
    public event Action? ConvertRequested;

    /// <summary>Asks for a file of the project's to be opened.</summary>
    public event Action<ProjectFile>? FileRequested;

    /// <summary>Asks for a file's menu at a point of the panel.</summary>
    public event Action<ProjectFile, Point>? FileMenuRequested;

    /// <summary>Asks for the menu of the project, or of the maps that aren't its own, at a point of the panel.</summary>
    public event Action<RootLine, Point>? RootMenuRequested;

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

    /// <summary>The last projects, a click from opening while there's none; empty with none to offer.</summary>
    internal IReadOnlyList<MenuRowItem> Recent => none.IsVisible ? [.. none.Children.OfType<MenuRowItem>().Where(row => row.IsVisible)] : [];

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

    /// <summary>The map picked, or what's in one: none with an object or a file.</summary>
    internal EditedMap? PickedMap => picked switch
    {
        MapLine { Object: null } line => line.Map,
        ContentLine line => line.Map,
        _ => null,
    };

    /// <summary>What's picked in a map that isn't an object.</summary>
    internal PartLine? PickedPart => picked as PartLine;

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
        Reveal(map, objects: true);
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

    /// <summary>Whether what's under a line is shown, for one that can have something.</summary>
    internal bool IsOpen(PanelLine line) => line is not (FileLine or PartLine or MapLine { Object: not null } or MapLine { Map.Hidden: true }) && (Filtering || !folded.Contains(line));

    /// <summary>How many there are under a heading.</summary>
    internal int CountOf(PanelLine line) => counts.GetValueOrDefault(line);

    /// <summary>How far in a line is, by what it's under.</summary>
    internal double IndentOf(PanelLine line) => 5 + 11 * DepthOf(line);

    private int DepthOf(PanelLine line) => line switch
    {
        RootLine => 0,
        KindLine => 1,
        FileLine => 2,
        ContentLine content => DepthOf(new MapLine(content.Map, null)) + 1,
        PartLine part => DepthOf(new MapLine(part.Map, null)) + 2,
        MapLine { Object: not null } own => DepthOf(own with { Object = null }) + 2,
        MapLine { Map: var map } => maps?.Project is null ? 0 : IsStray(map) ? 1 : 2,
        _ => 0,
    };

    // Whether a map isn't the project's: one of the game's, or a file from another folder. One not saved yet will be.
    /// <summary>The maps that can be closed together: all of them, or with a project those outside it, as its own are there with it.</summary>
    internal IReadOnlyList<EditedMap> Closable => maps is null ? [] : [.. maps.Maps.Where(map => maps.Project is null || IsStray(map))];

    private bool IsStray(EditedMap map) => maps?.Project is { } project && (map.File is not null || map.Game is not null) && !project.Has(map.File);

    // Opens what a map is under, and with its objects the map too.
    private void Reveal(EditedMap map, bool objects)
    {
        bool opened = IsStray(map) ? folded.Remove(new RootLine(null)) : folded.Remove(new RootLine(maps?.Project)) | folded.Remove(new KindLine(ProjectFileKind.Map));
        if (objects)
            opened |= folded.Remove(new MapLine(map, null)) | folded.Remove(new ContentLine(map, MapContent.Entities));
        if (opened)
            Fill();
    }

    /// <summary>What a kind of file is called, over those there are.</summary>
    internal static string NameOf(ProjectFileKind kind) => kind switch
    {
        ProjectFileKind.Map => "Map Data",
        ProjectFileKind.Archetypes => "Archetype Definitions",
        ProjectFileKind.Drawable => "Drawables",
        ProjectFileKind.DrawableDictionary => "Drawable Dictionaries",
        ProjectFileKind.Fragment => "Fragments",
        ProjectFileKind.Textures => "Texture Dictionaries",
        ProjectFileKind.Collision => "Static Collisions",
        ProjectFileKind.Navmesh => "Navigation Meshes",
        ProjectFileKind.Manifest => "Manifests",
        _ => "Other Files",
    };

    internal static string IconOf(ProjectFileKind kind) => kind switch
    {
        ProjectFileKind.Map => "hh-ymap",
        ProjectFileKind.Archetypes => "hh-ytyp",
        ProjectFileKind.Drawable => "box",
        ProjectFileKind.DrawableDictionary => "hh-dictionary",
        ProjectFileKind.Fragment => "hh-fragment",
        ProjectFileKind.Textures => "hh-ytd",
        ProjectFileKind.Collision => "hh-ybn",
        ProjectFileKind.Navmesh => "hh-ynv",
        ProjectFileKind.Manifest => "hh-ymf",
        _ => "file-text",
    };

    /// <summary>The colour of a kind of file's icon: a model's is the same whichever file it's in.</summary>
    internal static IBrush InkOf(ProjectFileKind kind) => kind switch
    {
        ProjectFileKind.Map => Hikari.Theme.InkMap,
        ProjectFileKind.Archetypes => Hikari.Theme.InkArchetypes,
        ProjectFileKind.Drawable or ProjectFileKind.DrawableDictionary or ProjectFileKind.Fragment => Hikari.Theme.InkModel,
        ProjectFileKind.Textures => Hikari.Theme.InkTextures,
        ProjectFileKind.Collision => Hikari.Theme.InkCollision,
        ProjectFileKind.Navmesh => Hikari.Theme.InkNavmesh,
        _ => Hikari.Theme.TextDim,
    };

    /// <summary>What a kind of thing in a map is called, over those there are.</summary>
    internal static string NameOf(MapContent content) => content switch
    {
        MapContent.MloInstances => "MLO Instances",
        MapContent.CarGenerators => "Car Generators",
        MapContent.GrassBatches => "Grass Batches",
        MapContent.PropBatches => "Prop Batches",
        MapContent.LodLights => "LOD Lights",
        MapContent.DistantLodLights => "Distant LOD Lights",
        MapContent.TimecycleModifiers => "Timecycle Modifiers",
        MapContent.BoxOccluders => "Box Occluders",
        MapContent.OccludeModels => "Occlude Models",
        _ => "Entities",
    };

    internal static string IconOf(MapContent content) => content switch
    {
        MapContent.MloInstances => "hh-mlo",
        MapContent.CarGenerators => "hh-car",
        MapContent.GrassBatches => "hh-grass",
        MapContent.PropBatches => "hh-props",
        MapContent.LodLights => "hh-lamp",
        MapContent.DistantLodLights => "hh-far",
        MapContent.TimecycleModifiers => "hh-tcm",
        MapContent.BoxOccluders or MapContent.OccludeModels => "hh-occ",
        _ => "box",
    };

    internal static IBrush InkOf(MapContent content) => content switch
    {
        MapContent.MloInstances => Hikari.Theme.InkArchetypes,
        MapContent.GrassBatches => Hikari.Theme.InkMap,
        MapContent.CarGenerators => Hikari.Theme.InkCollision,
        MapContent.LodLights or MapContent.DistantLodLights => Hikari.Theme.InkLight,
        MapContent.TimecycleModifiers => Hikari.Theme.InkTextures,
        MapContent.BoxOccluders or MapContent.OccludeModels => Hikari.Theme.InkNavmesh,
        _ => Hikari.Theme.InkModel,
    };

    /// <summary>Whether a file opens in a tab, or is a map to open once more.</summary>
    internal static bool CanOpen(ProjectFile file) => file.Kind == ProjectFileKind.Map || ViewModels.ExplorerViewModel.KindOf(System.IO.Path.GetFileName(file.Path)) is not null;

    /// <summary>The folder of the project a file is in, as its menu says it.</summary>
    internal static string PlaceIn(Project project, ProjectFile file) =>
        System.IO.Path.GetRelativePath(project.Folder, System.IO.Path.GetDirectoryName(file.Path)!) is var place and not "." ? $"in {ViewModels.MapSaving.Shorten(place, 50)}" : $"in {project.FolderName}";

    // The folders are looked for once each time the list is to show, not at every key of the filter.
    private void ListRecent(string filter)
    {
        if (!none.IsVisible || !IsVisible)
        {
            offered = null;
            return;
        }
        if (!ReferenceEquals(offered, maps))
        {
            offered = maps;
            none.Children.Clear();
            string[] folders = [.. WorldToolSettings.Projects(maps!.Edition.Id)];
            if (folders.Length > 0)
                none.Children.Add(new SectionHeading { Text = "RECENT", Margin = new Thickness(10, 6, 0, 6) });
            foreach (string folder in folders)
            {
                // Beside another of its name, the folder it's in too.
                string name = Project.NameOf(folder);
                bool twin = folders.Count(other => Project.NameOf(other) == name) > 1;
                var row = new MenuRowItem("package", name, twin ? System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(folder)) ?? "" : "");
                ThemedToolTip.Set(row, folder);
                row.Triggered += () => ProjectRequested?.Invoke(folder);
                none.Children.Add(row);
            }
        }
        foreach (MenuRowItem row in none.Children.OfType<MenuRowItem>())
            row.IsVisible = row.Text.Contains(filter, StringComparison.OrdinalIgnoreCase);
        if (none.Children is [TextBlock heading, ..])
            heading.IsVisible = Recent.Count > 0;
    }

    private static TextBlock Said(string text, IBrush ink) =>
        new() { Text = text, FontFamily = Hikari.Theme.UiFont, FontSize = Hikari.Theme.FontSize, Foreground = ink, TextWrapping = TextWrapping.Wrap };

    // The lines as the maps now are; those that stay keep their rows.
    private void Fill()
    {
        string filter = Filter.Text?.Trim() ?? "";
        var now = new List<PanelLine>();
        counts.Clear();
        if (maps?.Project is { } project)
        {
            HashSet<string> open = new(maps.Maps.Select(map => map.File).OfType<string>(), StringComparer.OrdinalIgnoreCase);
            var within = new List<PanelLine>();
            var kind = new KindLine(ProjectFileKind.Map);
            int count = List(maps.Maps.Where(map => !IsStray(map)), within, IsOpen(kind));
            foreach (var files in project.Files.Concat(maps.Files.Where(file => file.FromGame).Select(file => file.File)).Where(file => !open.Contains(file.Path) && file.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)).GroupBy(file => file.Kind).OrderBy(files => files.Key))
            {
                // Maps that couldn't be opened are after the others.
                var heading = new KindLine(files.Key);
                if (heading == kind)
                    count += files.Count();
                else
                    within.Add(heading);
                counts[heading] = files.Count();
                if (IsOpen(heading))
                    within.AddRange(files.OrderBy(file => file.Name, StringComparer.OrdinalIgnoreCase).Select(file => new FileLine(file)));
            }
            if (count > 0)
                within.Insert(0, kind);
            counts[kind] = count;
            Under(new RootLine(project), within, always: filter.Length == 0);
            var strays = new List<PanelLine>();
            List(maps.Maps.Where(IsStray), strays, true);
            Under(new RootLine(null), strays, always: false);
        }
        else
        {
            List(maps?.Maps ?? [], now, true);
        }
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
        none.IsVisible = nothing && maps is { Project: null };
        ListRecent(filter);
        empty.IsVisible = nothing && maps is { Files.Count: 0, Project.Files.Count: 0 };
        unsaved.IsVisible = maps is { Unsaved: > 0 } or { Files.Count: > 0 };
        Refresh();

        // Lists maps with what's in them, but for what the filter leaves out; how many.
        int List(IEnumerable<EditedMap> from, List<PanelLine> into, bool shown)
        {
            int count = 0;
            foreach (EditedMap map in from)
            {
                PlacedObject[] found = [.. map.Objects.Where(placed => placed.Item.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))];
                MapPart[] parts = filter.Length == 0 ? [.. map.Parts] : [.. map.Parts.Where(part => maps!.NameOf(part).Contains(filter, StringComparison.OrdinalIgnoreCase))];
                if (found.Length + parts.Length == 0 && !map.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
                    continue;
                count++;
                var line = new MapLine(map, null);
                if (shown)
                    into.Add(line);
                if (!shown || !IsOpen(line))
                    continue;
                Content(MapContent.Entities, found.Length, () => found.Select(placed => new MapLine(map, placed)));
                foreach (var kind in parts.GroupBy(part => part.Content).OrderBy(kind => kind.Key))
                    Content(kind.Key, kind.Count(), () => kind.Select(part => new PartLine(map, part)));

                void Content(MapContent content, int many, Func<IEnumerable<PanelLine>> own)
                {
                    if (many == 0)
                        return;
                    var heading = new ContentLine(map, content);
                    // Many of one kind would have the others far below.
                    if (listed.Add(heading) && many > ManyLines)
                        folded.Add(heading);
                    into.Add(heading);
                    counts[heading] = many;
                    if (IsOpen(heading))
                        into.AddRange(own());
                }
            }
            return count;
        }

        void Under(RootLine root, List<PanelLine> own, bool always)
        {
            if (own.Count == 0 && !always)
                return;
            now.Add(root);
            if (IsOpen(root))
                now.AddRange(own);
        }

        bool There(PanelLine line) => line is PartLine { Map: var at, Part: var part } ? maps?.Maps.Contains(at) == true && at.Parts.Contains(part) : line is MapLine own ? maps?.Maps.Contains(own.Map) == true && (own.Object is null || ReferenceEquals(own.Object.Map, own.Map)) : lines.Contains(line);
    }

    internal bool IsPicked(PanelLine line) => line is MapLine { Object: { } placed } ? lit.Contains(placed) : line == picked;

    private void Select(PanelLine line)
    {
        picked = line;
        int at = lines.IndexOf(line);
        if (at >= 0)
            wheel.EnsureVisible(at * RowHeight, (at + 1) * RowHeight);
        Refresh();
        Moved?.Invoke();
    }

    /// <summary>Picks a line: its object in the world, or its map to place in.</summary>
    internal void Pick(MapLine line)
    {
        anchor = line;
        PickAll(line.Object is { } placed ? [placed] : [], line);
    }

    // Picks objects, the keyboard at a line. With none, a map's picked.
    private void PickAll(IReadOnlyList<PlacedObject> objects, MapLine at)
    {
        Choose(objects);
        Select(at);
        Lead(() =>
        {
            if (objects.Count > 0)
                Picked?.Invoke(objects);
            else
                MapPicked?.Invoke();
        });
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
            Fold(line);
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

    /// <summary>A click on something in a map picks it, and the second goes to it.</summary>
    internal void Click(PartLine line, bool twice)
    {
        list.Focus();
        GoTo(line);
        if (twice)
            FrameRequested?.Invoke();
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
        if (((line as ContentLine)?.Map ?? (line as PartLine)?.Map) is not { } map || maps is null)
            return;
        maps.Current = map;
        if (line is PartLine)
            Lead(() => MapPicked?.Invoke());
    }

    // What Enter, or a click, does to a line that isn't a map's.
    private void Open(PanelLine? line)
    {
        if (line is FileLine { File: var file })
        {
            if (CanOpen(file))
                FileRequested?.Invoke(file);
        }
        else if (line is not (null or PartLine))
        {
            Fold(line);
        }
    }

    // Folds a line, or opens it again.
    private void Fold(PanelLine line)
    {
        if (!folded.Remove(line))
            folded.Add(line);
        Fill();
    }

    /// <summary>Shows a map with only its name, its objects a click away: one opened can have thousands.</summary>
    /// <param name="fill">Not for one whose line comes with what's told next.</param>
    internal void Fold(EditedMap map, bool fill = true)
    {
        if (folded.Add(new MapLine(map, null)) && fill)
            Fill();
    }

    internal void OpenMenu(FileLine line, Point at)
    {
        GoTo(line);
        FileMenuRequested?.Invoke(line.File, at);
    }

    internal void OpenMenu(RootLine line, Point at)
    {
        GoTo(line);
        RootMenuRequested?.Invoke(line, at);
    }

    /// <summary>Folds every kind of file and every map.</summary>
    internal void CollapseAll()
    {
        folded.UnionWith(counts.Keys.OfType<KindLine>());
        folded.UnionWith(maps?.Maps.Select(map => new MapLine(map, null)) ?? []);
        Fill();
    }

    internal void OpenMenu(PartLine line, Point at)
    {
        GoTo(line);
        PartMenuRequested?.Invoke(line, at);
    }

    internal void OpenMenu(MapLine line, Point at)
    {
        if (!IsPicked(line))
            Pick(line);
        MenuRequested?.Invoke(line, at);
    }

    /// <summary>The project's menu, while it's open.</summary>
    internal DropdownWindow? ProjectMenu { get; private set; }

    // The project first: with none, what opens one; with one, what's done to it and what's in it. Files can be opened and
    // made with none too.
    private void OpenProjectMenu()
    {
        if (ProjectMenu is not null || maps is not { } all)
        {
            ProjectMenu?.Close();
            return;
        }
        Project? project = all.Project;
        var rows = new MenuRows(210);
        if (project is not null)
            rows.Heading(project.Name, ViewModels.MapSaving.Shorten(project.Folder, 40));
        else
        {
            Projects();
            rows.Separator();
        }
        AddNewFile(rows, all);
        if (project is null)
            rows.Item("folder", "Open files…", () => OpenRequested?.Invoke());
        else
        {
            rows.Item("link", "Add files…", () => AddFilesRequested?.Invoke());
            rows.Item("external-link", "Show in Explorer", () => RevealRequested?.Invoke(project.Folder));
        }
        rows.Separator();
        AddSaving(rows, all);
        if (project is null)
            rows.Item("copy-x", "Close all", () => CloseAllRequested?.Invoke(), enabled: Closable.Count > 0);
        else
        {
            rows.Separator();
            rows.Item("settings", "Project settings…", () => SettingsRequested?.Invoke());
            AddConverting(rows, all);
            if (Closable.Count > 0)
                rows.Item("copy-x", "Close files outside the project", () => CloseAllRequested?.Invoke());
            rows.Item("x", "Close project", () => CloseProjectRequested?.Invoke());
            rows.Separator();
            Projects();
        }
        ProjectMenu = DropdownWindow.OpenUnder(ProjectButton, rows, 4, left: true);
        if (ProjectMenu is not null)
            ProjectMenu.Closed += (_, _) => ProjectMenu = null;

        void Projects()
        {
            rows.Item("package", "New project…", () => NewProjectRequested?.Invoke());
            rows.Item("package-open", "Open project…", () => PickProjectRequested?.Invoke(false), ProjectSettings.Extension);
            rows.Item("folder-open", "Open folder…", () => PickProjectRequested?.Invoke(true));
            string[] recent = [.. WorldToolSettings.Projects(all.Edition.Id).Where(folder => !string.Equals(folder, project?.Folder, StringComparison.OrdinalIgnoreCase))];
            rows.Submenu("clock", "Open recent", submenu =>
            {
                // Where one is, only beside another of its name: a tooltip would be cut off at the menu's edge.
                foreach (string folder in recent)
                    submenu.Item("package", Project.NameOf(folder), () => ProjectRequested?.Invoke(folder), recent.Count(other => Project.NameOf(other) == Project.NameOf(folder)) > 1
                        ? ViewModels.MapSaving.Shorten(folder, 40) : "");
            }, recent.Length > 0, 180);
        }
    }

    /// <summary>The kinds of file there are to make, in a submenu.</summary>
    internal void AddNewFile(MenuRows rows, MapEdits all) => rows.Submenu("plus", "New file", kinds =>
    {
        kinds.Item(IconOf(ProjectFileKind.Map), "Map Data", NewMap, all.Edition.Game.Module.MapFormat(all.Edition)?.Extension ?? "", ink: InkOf(ProjectFileKind.Map));
        // There's no editor of them yet.
        kinds.Item(IconOf(ProjectFileKind.Archetypes), "Archetype Definition", () => { }, ".ytyp", enabled: false, InkOf(ProjectFileKind.Archetypes));
    }, least: 210);

    /// <summary>What saves everything that's changed.</summary>
    internal void AddSaving(MenuRows rows, MapEdits all)
    {
        int changed = all.Unsaved + all.Files.Count;
        rows.Item("save", "Save all", () => _ = SaveMapsDialog.Save(this, all, direct: true), changed > 0 ? $"{changed} changed" : "", changed > 0);
        rows.Item("folder-output", "Save to folder…", () => _ = SaveMapsDialog.Save(this, all, direct: false), enabled: all.Unsaved > 0);
    }

    /// <summary>What makes the project for the other edition of its game, where there's one.</summary>
    internal void AddConverting(MenuRows rows, MapEdits all)
    {
        if (all.Project is { } project && all.Edition.Game.Module.MapFormat(all.Edition)?.ConvertsTo(project.EditionIn(all.Edition)) is { } other)
            rows.Item("arrow-right-left", $"Convert to {other.Title}…", () => ConvertRequested?.Invoke());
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
        // One of the game's keeps the name it knows it by.
        if (map.Game is not null)
            return;
        Filter.Text = "";
        Reveal(map, objects: false);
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
            (row as LineRow)?.Refresh();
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
                EditedMap? all = (picked as MapLine)?.Map ?? (picked as ContentLine)?.Map ?? (picked as PartLine)?.Map ?? maps?.Current;
                // A map folded is opened, for what's picked to be seen.
                if (all is not null)
                    Reveal(all, objects: true);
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
            case Key.Right when at >= 0 && Folds(picked!) && !IsOpen(picked!):
            case Key.Left when at >= 0 && Folds(picked!) && IsOpen(picked!):
                Fold(picked!);
                break;
            case Key.Left when at >= 0:
                // To what it's under.
                int depth = DepthOf(picked!);
                if (lines.Take(at).LastOrDefault(line => DepthOf(line) < depth) is { } over)
                    GoTo(over);
                break;
            case Key.Enter when picked is not (null or MapLine or PartLine):
                Open(picked);
                break;
            case Key.Left or Key.Right:
                break;
            case Key.Enter when chosen.Count > 0 || picked is PartLine:
                FrameRequested?.Invoke();
                break;
            case Key.Delete when chosen.Count > 0:
                DeleteRequested?.Invoke(chosen);
                break;
            case Key.Delete when picked is PartLine { Map: var from, Part: var gone }:
                PartDeleteRequested?.Invoke(from, gone);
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

        static bool Folds(PanelLine line) => line is not (FileLine or PartLine or MapLine { Object: not null } or MapLine { Map: { Hidden: true } or { Objects.Count: 0, Parts.Count: 0 } });
    }
}

/// <summary>A row of the panel of maps: a map's name and whether it's changed; or an object's name.</summary>
internal sealed class MapRow : LineRow
{
    private const double ChevronCell = 20, Chevron = 10;

    private readonly LucideIcon chevron = new() { Width = Chevron, Height = Chevron, Weight = 1.6, Stroke = Hikari.Theme.TextDim, IsHitTestVisible = false };

    private readonly LucideIcon icon = new() { Width = 14, Height = 14, Weight = 1.6, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center };

    private readonly TextBlock label = new()
    {
        FontFamily = Hikari.Theme.MonoFont,
        FontSize = Hikari.Theme.SmallFontSize,
        TextTrimming = Hikari.Theme.NameTrimming,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(8, 0),
    };

    // Hides the map, or shows it again: there under the pointer, and for as long as it's hidden.
    private readonly LucideIcon eye = new() { Width = 13, Height = 13, Weight = 1.6, IsHitTestVisible = false };
    private readonly Border eyeCell = new() { Width = 21, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand), IsVisible = false };

    // One from outside the project's folder.
    private readonly LucideIcon link = new() { IconName = "link", Width = 12, Height = 12, Weight = 1.6, Stroke = Hikari.Theme.TextDim, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center, IsVisible = false, IsHitTestVisible = false };

    private readonly Ellipse dot = new() { Width = 6, Height = 6, Fill = Hikari.Theme.Text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };

    private readonly Panel cell;
    private FlatTextField? name;

    public MapRow()
    {
        Height = MapsPanel.RowHeight;
        BorderThickness = new Thickness(1);
        CornerRadius = Hikari.Theme.ItemCorner;
        cell = new Panel { Width = ChevronCell, Children = { chevron } };
        DockPanel.SetDock(cell, Dock.Left);
        DockPanel.SetDock(icon, Dock.Left);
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
        Child = new DockPanel { Children = { cell, icon, eyeCell, link, dot, new Panel { Children = { label } } } };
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

    private MapsPanel? Maps => Lines;

    internal void FocusName()
    {
        name?.Focus();
        name?.SelectAll();
    }

    internal override void Refresh()
    {
        if (Line is not { } line)
            return;
        MapsPanel? maps = Maps;
        bool picked = maps?.IsPicked(line) == true, map = line.Object is null, typing = map && maps?.Renaming == line.Map;
        bool hidden = line.Map.Hidden;
        chevron.IsVisible = map && line.Map.Objects.Count + line.Map.Parts.Count > 0 && !hidden;
        eyeCell.IsVisible = map && !typing && (hidden || IsPointerOver);
        link.IsVisible = map && !typing && maps?.Maps?.Project?.IsOutside(line.Map.File) == true;
        eye.IconName = hidden ? "eye-off" : "eye";
        eye.Stroke = Hikari.Theme.TextDim;
        AutomationProperties.SetName(eyeCell, hidden ? "Show" : "Hide");
        chevron.IconName = maps?.IsOpen(line) == true ? "chevron-down" : "chevron-right";
        // The chevron is in the middle of its cell, which begins before the indent.
        cell.Margin = new Thickness((maps?.IndentOf(line) ?? 0) + MapsPanel.Leaf - ChevronCell - BorderThickness.Left, 0, 0, 0);
        icon.IconName = map ? "hh-ymap" : "box";
        icon.Stroke = map ? Hikari.Theme.InkMap : Hikari.Theme.InkModel;
        icon.Opacity = hidden ? .5 : 1;
        label.Text = map ? line.Map.Name : line.Object!.Item.Name;
        label.Foreground = hidden && !picked ? Hikari.Theme.TextDim : picked || map ? Hikari.Theme.Text : Hikari.Theme.TextRow;
        dot.IsVisible = map && line.Map.Changed && !typing;
        AutomationProperties.SetName(this, label.Text);
        ShowName(typing);
        // While its name is typed, the row is the field.
        Background = typing ? Hikari.Theme.InsetBg : picked ? Hikari.Theme.SelectionWash : IsPointerOver ? Hikari.Theme.HoverChrome : Brushes.Transparent;
        BorderBrush = typing ? name!.Invalid ? Hikari.Theme.Error : Hikari.Theme.Accent : picked ? Hikari.Theme.SelectionRing : Brushes.Transparent;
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
            FontFamily = Hikari.Theme.MonoFont,
            FontSize = Hikari.Theme.SmallFontSize,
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
