using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using HikariHopper.Core;
using HikariHopper.Rendering.World;
using HikariHopper.Views.Controls;

namespace HikariHopper.Views;

/// <summary>
/// The shelf under the world: the pictures of every object its game's maps can place, in folders by what they're for
/// (<see cref="ObjectFolderTree"/>), found by name and by what they are, and narrowed to some (<see cref="ObjectFilterBar"/>).
/// What's looked for is looked for in all of them, and the folders are those of what's found. The pictures in sight are the ones made
/// (<see cref="ObjectPictures"/>), as they come into sight. A click picks an object to place in the world, or the arrow
/// keys pick one from the search field or the shelf and Enter places it; a double-click opens its model. The star on a
/// picture keeps its object among the favourites, a folder of their own.
/// </summary>
internal sealed class ObjectShelf : Border
{
    internal const string Title = "Asset Browser";

    /// <summary>About how wide a tile is: a row's share its width, a little more or less each.</summary>
    internal const double TileWidth = 118;

    /// <summary>The least height it's shown at, its margins included: one row of objects.</summary>
    internal const double LeastHeight = 200;

    // The folders', and the search field's above them.
    private const double SideWidth = 260;

    private readonly ScrollViewer scroller;
    private readonly ItemsControl list;
    private readonly SmoothScrolling wheel;
    private readonly TextBlock count;
    private readonly TextBlock none;
    private readonly StackPanel nothing;
    private readonly ChromeToolButton unfilter;
    private readonly ChromeToolButton forget;
    private readonly Panel top;
    private readonly StackPanel end;
    private readonly StackPanel place;
    private readonly ChromeToolButton placeIn;
    private WorldIndex? world;
    private ObjectPictures? pictures;
    private IReadOnlyList<WorldObject> found = [];
    private bool wanting;

    // The favourites of the world's game, by name.
    private IReadOnlySet<string> favourites = new HashSet<string>();

    private const string PlaceLabel = "Place in";

    // The letters of a map's name its button has room for.
    private const int LongestMap = 28;

    // How many objects are in a row; 0 before they're in rows.
    private int columns;

    // Whether the folders and tiles are this world's.
    private bool filled;

    // What the folders shown go by, as the setting was.
    private bool sorted;

    public ObjectShelf()
    {
        Background = Ui.Theme.SidebarBg;
        BorderBrush = Ui.Theme.BorderHard;
        ClipToBounds = true;
        Search = new FlatTextField
        {
            Width = SideWidth,
            Height = 28,
            HorizontalAlignment = HorizontalAlignment.Left,
            LeadingIcon = "search",
            PlaceholderText = "Search objects and categories",
            TrailingSpace = 14,
        };
        AutomationProperties.SetName(Search, "Search objects and categories");
        forget = new ChromeToolButton { IconKind = "close", IconSize = 11, Bordered = false, Width = 20, Height = 20, Margin = new Thickness(SideWidth - 24, 0, 0, 0), IsVisible = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(forget, "Clear search");
        forget.Click += (_, _) => Search.Text = "";
        count = new TextBlock
        {
            FontFamily = Ui.Theme.MonoFont,
            FontSize = 11,
            Foreground = Ui.Theme.TextFaint,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0),
        };
        placeIn = new ChromeToolButton
        {
            Height = 24,
            Raised = true,
            CornerRadius = Ui.Theme.ControlCorner,
            IsVisible = false,
        };
        ThemedToolTip.Set(placeIn, "The map objects are placed in");
        AutomationProperties.SetName(placeIn, "Map to place in");
        placeIn.Click += (_, _) => MapRequested?.Invoke(placeIn);
        var chooser = new Panel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                placeIn,
                new LucideIcon { IconName = "map", Width = 12, Height = 12, Margin = new Thickness(9, 0), Weight = 1.6, Stroke = Ui.Theme.TextDim,
                    HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false },
                new LucideIcon { IconName = "chevron-up", Width = 9, Height = 9, Margin = new Thickness(8, 0), Weight = 1.6, Stroke = Ui.Theme.TextDim,
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false },
            },
        };
        place = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            IsVisible = false,
            Children =
            {
                new TextBlock { Text = PlaceLabel, FontFamily = Ui.Theme.UiFont, FontSize = Ui.Theme.FontSize, Foreground = Ui.Theme.TextDim, VerticalAlignment = VerticalAlignment.Center },
                chooser,
            },
        };
        Filters = new ObjectFilterBar { Margin = new Thickness(SideWidth + 1 + Ui.Theme.ScrollbarWidth + 14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
        Filters.Changed += Fill;
        end = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, HorizontalAlignment = HorizontalAlignment.Right, Children = { count, place } };
        top = new Panel { Height = 44, Margin = new Thickness(8, 0), Children = { Search, forget, Filters, end } };
        top.SizeChanged += (_, _) => Fit();
        DockPanel.SetDock(top, Dock.Top);
        Sorting = new SegmentedSwitch
        {
            Height = 26,
            Margin = new Thickness(8, 0, 0, 8),
            Sides =
            {
                new SwitchSide { Text = "By type", Label = "By type", ToolTip = "Everything together, by what it is", Width = SideWidth / 2 - 2 },
                new SwitchSide { Text = "By source", Label = "By source", ToolTip = "The base game, interiors, map areas and each DLC apart", Width = SideWidth / 2 - 2 },
            },
        };
        Sorting.SideRequested += (_, side) => WorldToolSettings.ObjectsBySource = side == 1;
        DockPanel.SetDock(Sorting, Dock.Top);
        Folders = new ObjectFolderTree { Width = SideWidth, Margin = new Thickness(8, 0, 0, 6) };
        Folders.Changed += ShowFound;
        Folders.Entered += EnterTiles;
        Folders.Left += () => Left?.Invoke();
        var side = new DockPanel { Children = { Sorting, Folders } };
        DockPanel.SetDock(side, Dock.Left);
        var divider = new Border { Width = 1, Margin = new Thickness(8, 0, 0, 8), Background = Ui.Theme.BorderSoft };
        DockPanel.SetDock(divider, Dock.Left);
        list = new ItemsControl
        {
            Focusable = true,
            FocusAdorner = null,
            Background = Brushes.Transparent,
            // As far from the divider as the scroll bar's gutter keeps it from the other edge.
            Margin = new Thickness(Ui.Theme.ScrollbarWidth, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Top,
            ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel()),
            ItemTemplate = new FuncDataTemplate<ObjectTileRow>((_, _) => new ObjectTileStrip(), supportsRecycling: true),
        };
        AutomationProperties.SetName(list, Title);
        scroller = new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Margin = new Thickness(0, 0, 0, 6),
            Content = list,
        };
        if (Application.Current?.TryGetResource("QuietScrollViewer", null, out object? theme) == true)
            scroller.Theme = (ControlTheme)theme!;
        wheel = SmoothScrolling.Attach(scroller);
        scroller.SizeChanged += (_, _) => Wrap();
        none = new TextBlock
        {
            FontFamily = Ui.Theme.UiFont,
            FontSize = Ui.Theme.FontSize,
            Foreground = Ui.Theme.TextDim,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        unfilter = new ChromeToolButton { Text = "Clear filters", Width = 96, Height = 26, Raised = true, CornerRadius = Ui.Theme.ControlCorner, HorizontalAlignment = HorizontalAlignment.Center };
        unfilter.Click += (_, _) => Filters.Clear();
        nothing = new StackPanel { Spacing = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 30), IsVisible = false, Children = { none, unfilter } };
        Child = new DockPanel { Children = { top, side, divider, new Panel { Children = { scroller, nothing } } } };
        Search.PropertyChanged += (_, e) =>
        {
            if (e.Property != TextBox.TextProperty)
                return;
            forget.IsVisible = Search.Text is { Length: > 0 };
            Fill();
        };
        Search.KeyDown += OnSearchKey;
        list.KeyDown += OnListKey;
        PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty)
                ShowWorld();
        };
    }

    /// <summary>Asks for an object to be placed in the world.</summary>
    public event Action<WorldObject>? PlaceRequested;

    /// <summary>Asks which map objects are to be placed in, from the button that says it.</summary>
    public event Action<Control>? MapRequested;

    /// <summary>Asks for an object's model to be opened.</summary>
    public event Action<WorldObject>? OpenRequested;

    /// <summary>Asks for an object's menu, at a point of the shelf.</summary>
    public event Action<WorldObject, Point>? MenuRequested;

    /// <summary>Escape with nothing left to clear: the keyboard goes back to the world.</summary>
    public event Action? Left;

    /// <summary>The search field.</summary>
    internal FlatTextField Search { get; }

    /// <summary>What the folders go by: what the objects are, or where they're from. Only there if the game's folders have both.</summary>
    internal SegmentedSwitch Sorting { get; }

    /// <summary>What narrows the objects to some of them.</summary>
    internal ObjectFilterBar Filters { get; }

    /// <summary>The folders of the objects.</summary>
    internal ObjectFolderTree Folders { get; }

    /// <summary>What it says of the objects shown: the file they're from, if it's one or two, and how many they are; for tests.</summary>
    internal string? Counted => count.Text;

    /// <summary>The object picked; none before one is, or once the search leaves it out.</summary>
    public WorldObject? Picked { get; private set; }

    /// <summary>The objects the search found, in order.</summary>
    internal IReadOnlyList<WorldObject> Found => found;

    /// <summary>What it says in the tiles' place when it finds none; for tests.</summary>
    internal string? Nothing => nothing.IsVisible ? none.Text : null;

    /// <summary>The tiles drawn, row by row.</summary>
    internal IReadOnlyList<ObjectTile> Tiles => [.. list.GetRealizedContainers().OrderBy(list.IndexFromContainer)
        .OfType<ContentPresenter>().Select(place => place.Child).OfType<ObjectTileStrip>().SelectMany(strip => strip.Tiles)];

    /// <summary>The world whose objects it shows; null lets go of the last one's.</summary>
    public WorldIndex? World
    {
        get => world;
        set
        {
            if (ReferenceEquals(world, value))
                return;
            pictures?.Dispose();
            pictures = null;
            world = value;
            project = null;
            Picked = null;
            filled = false;
            ShowWorld();
        }
    }

    /// <summary>The game whose favourites it keeps, by its id; set before its world.</summary>
    public string Game { get; set; } = "";

    // The objects of the mod open beside the world, in a folder of their own over the game's.
    private WorldObjectFolder? project;

    /// <summary>Shows the objects of the mod open beside the world, none for null; pictures that aren't what they were are taken again.</summary>
    public void ShowProject(WorldObjectFolder? folder, Func<WorldAssetKey, bool> changed)
    {
        pictures?.Forget(changed);
        if (project is null && folder is null)
        {
            foreach (ObjectTile tile in Tiles)
                tile.Refresh();
            return;
        }
        project = folder;
        filled = false;
        ShowWorld();
    }

    // All there are to place: the mod's first, then the game's but for those it has its own of.
    private IReadOnlyList<WorldObject> All()
    {
        if (world is null || project is null)
            return world?.Objects ?? [];
        HashSet<uint> own = [.. project.Objects.Select(item => item.Hash)];
        return [.. project.Objects, .. world.Objects.Where(item => !own.Contains(item.Hash))];
    }

    private IReadOnlyList<WorldObject> all = [];

    /// <summary>Whether an object is one of the favourites.</summary>
    internal bool IsFavourite(WorldObject item) => favourites.Contains(item.Name);

    /// <summary>Makes an object a favourite, or no longer one.</summary>
    internal void ToggleFavourite(WorldObject item)
    {
        ObjectFavourites.Set(Game, item.Name, !IsFavourite(item));
        if (IsFavourite(item))
            Tiles.FirstOrDefault(tile => ReferenceEquals(tile.Item, item))?.Star.Pop();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        ObjectFavourites.Changed += OnFavourites;
        WorldToolSettings.Changed += OnSettings;
        if (filled)
            OnFavourites();
        OnSettings();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        ObjectFavourites.Changed -= OnFavourites;
        WorldToolSettings.Changed -= OnSettings;
    }

    private void OnFavourites()
    {
        if (!filled)
            return;
        // While they're the ones shown, one taken away goes at once, the rest staying where they were scrolled to.
        Folders.ShowFavourites(Favourites());
        if (FavouritesShown)
        {
            double at = scroller.Offset.Y;
            ShowFound();
            UpdateLayout();
            wheel.ScrollTo(Math.Min(at, Math.Max(0, scroller.Extent.Height - scroller.Viewport.Height)));
        }
        foreach (ObjectTile tile in Tiles)
            tile.Refresh();
    }

    private bool FavouritesShown => Folders.Lines.Any(line => line.Favourites && ReferenceEquals(line.Folder, Folders.Picked));

    // Read again, as a folder; one this world hasn't isn't in it.
    private WorldObjectFolder Favourites()
    {
        favourites = ObjectFavourites.Of(Game);
        return new WorldObjectFolder("Favourites", [], favourites.Count == 0 ? [] : [.. results.Where(IsFavourite)]);
    }

    // The folders, and the pictures' threads and renderer, are only made once the shelf is seen.
    private void ShowWorld()
    {
        if (IsVisible && !filled)
        {
            filled = true;
            all = All();
            Fill();
        }
        if (IsVisible && world is not null && pictures is null)
        {
            pictures = new ObjectPictures(world);
            pictures.Made += OnMade;
        }
        if (!IsVisible)
            pictures?.Want([]);
        else
            Want();
        foreach (ObjectTile tile in Tiles)
            tile.Refresh();
    }

    // What's looked for, as words, and the objects it and the filters let through, the first ones first.
    private string[] words = [];
    private IReadOnlyList<WorldObject> results = [];

    // The folder picked before anything was looked for, by its path.
    private string before = "";

    // Finds what's looked for in all the objects the filters let through, and shows the folders with what's found of theirs.
    private void Fill()
    {
        if (!filled)
            return;
        IReadOnlyList<WorldObjectFolder> folders = world?.ObjectFolders ?? [];
        bool both = folders.Any(folder => folder.BySource), bySource = both && WorldToolSettings.ObjectsBySource;
        sorted = WorldToolSettings.ObjectsBySource;
        Sorting.IsVisible = both;
        Sorting.SelectedIndex = bySource ? 1 : 0;
        WorldObjectFolder[] shown = [.. project is null ? [] : new[] { project }, .. folders.Where(folder => folder.BySource == bySource)];
        Filters.Show(world, project, By);
        string[] typed = WorldObjectSearch.Words(Search.Text), last = words;
        words = typed;
        // Always by what they are, and by where they're from too while the folders are by that.
        WorldObjectSearch.Called[] called = [.. words.Select(word => WorldObjectSearch.Look([.. bySource ? folders.Where(folder => !folder.BySource) : [], .. shown], word))];
        IReadOnlyList<WorldObject> through = world is null ? [] : Filters.Filter.Of(all, world, project);
        results = WorldObjectSearch.Find(through, words, called);
        if (results.Count < all.Count)
        {
            var these = new HashSet<WorldObject>(results, ReferenceEqualityComparer.Instance);
            shown = [.. shown.Select(folder => folder.With(these)).OfType<WorldObjectFolder>()];
        }
        string? pick = null;
        if (last.Length == 0 && words.Length > 0)
        {
            before = Folders.PickedPath ?? "";
            pick = "";
        }
        else if (last.Length > 0 && words.Length == 0)
        {
            // On the folder picked of those found, if one was, or back on the one before.
            pick = Folders.PickedPath ?? before;
        }
        if (!words.SequenceEqual(last))
            Folders.Look(words, called.SelectMany(each => each.Over));
        Folders.Show(shown, results.Count, Favourites(), pick);
        ShowFound();
    }

    // The objects a filter's choices are counted among: those found in the folder picked, but for what one part of it leaves out.
    private IReadOnlyList<WorldObject> By(Func<WorldObjectFilter, IReadOnlyList<WorldObject>, IReadOnlyList<WorldObject>> through)
    {
        if (world is null)
            return [];
        IReadOnlyList<WorldObject> among = all;
        if (Folders.PickedPath is { } path)
        {
            // The whole of the folder, not only what's left of it.
            IEnumerable<WorldObjectFolder> from = [.. project is null ? [] : new[] { project }, .. world.ObjectFolders.Where(folder => folder.BySource == (Sorting.SelectedIndex == 1))];
            WorldObjectFolder? folder = null;
            foreach (string name in path.Split('/'))
            {
                folder = from.FirstOrDefault(each => each.Name == name);
                from = folder?.Folders ?? [];
            }
            among = FavouritesShown ? [.. all.Where(IsFavourite)] : folder?.Objects ?? all;
        }
        among = through(Filters.Filter, among);
        if (words.Length == 0)
            return among;
        WorldObjectSearch.Called[] called = [.. words.Select(word => WorldObjectSearch.Look(world.ObjectFolders.Where(folder => !folder.BySource || Sorting.SelectedIndex == 1), word))];
        return WorldObjectSearch.Find(among, words, called);
    }

    // What the folders go by is one setting for every world open.
    private void OnSettings()
    {
        if (filled && sorted != WorldToolSettings.ObjectsBySource)
            Fill();
    }

    // The objects of the folder picked, or all that were found.
    private void ShowFound()
    {
        WorldObjectFolder? folder = Folders.Picked;
        // In the order they were found.
        if (folder is null)
            found = results;
        else if (words.Length == 0)
            found = WorldObjectSearch.Find(folder.Objects, []);
        else
        {
            var its = new HashSet<WorldObject>(folder.Objects, ReferenceEqualityComparer.Instance);
            found = [.. results.Where(its.Contains)];
        }
        if (Picked is not null && !found.Contains(Picked))
            Picked = null;
        wheel.ScrollTo(0);
        columns = 0;
        Wrap();
        string total = found.Count.ToString("N0", CultureInfo.CurrentCulture);
        bool starred = FavouritesShown;
        count.Text = !starred && folder is { Folders.Count: 0, Files: { Count: 1 or 2 } files } ? $"{string.Join(", ", files)} · {total}" : found.Count == 1 ? "1 object" : $"{total} objects";
        nothing.IsVisible = found.Count == 0 && world is not null;
        string asked = words.Length == 0 ? "" : $"“{Search.Text?.Trim()}”";
        bool narrowed = !Filters.Filter.IsEmpty;
        none.Text = starred && favourites.Count == 0 ? "No favourites yet: click the star on an object’s picture to keep it here"
            : narrowed ? asked.Length > 0 ? $"Nothing called {asked} gets through the filters" : $"No {(starred ? "favourite" : "object")} gets through the filters"
            : $"No object or category is called {asked}";
        unfilter.IsVisible = narrowed;
        Fit();
    }

    // As much as there's room for: without how many there are first, then with the filters' icons alone.
    private void Fit()
    {
        double room = top.Bounds.Width - Filters.Margin.Left - 16;
        if (room <= 0)
            return;
        room -= place.IsVisible ? ObjectFilterButton.WidthOf(PlaceLabel) + place.Spacing + placeIn.Width + end.Spacing : 0;
        // The count's letters are all as wide as each other, about two thirds of their height.
        count.IsVisible = Filters.WholeWidth + (count.Text?.Length ?? 0) * count.FontSize * .65 + 12 <= room;
        Filters.Compact = Filters.WholeWidth > room;
    }

    /// <summary>How many objects are in a row.</summary>
    internal int Columns => Math.Max(1, columns);

    // The objects found in rows as wide as the shelf, wrapped again as that many more or fewer fit.
    private void Wrap()
    {
        int fit = Math.Max(1, (int)Math.Round((scroller.Bounds.Width - list.Margin.Left - Ui.Theme.ScrollbarWidth) / TileWidth));
        if (fit == columns)
            return;
        // Captions can take several lines. Keep the first row that is mostly in sight at the top when reflowing.
        int first = columns == 0 ? 0 : list.GetRealizedContainers()
            .Where(row => row.Bounds.Center.Y > scroller.Offset.Y).Select(list.IndexFromContainer).DefaultIfEmpty(0).Min() * columns;
        columns = fit;
        list.ItemsSource = Enumerable.Range(0, (found.Count + fit - 1) / fit).Select(row => new ObjectTileRow(found, row * fit, fit)).ToArray();
        if (first == 0)
            return;
        // Once this layout, which gave the shelf its new width, is over: another can't be made in it. Before a frame's drawn.
        Dispatcher.UIThread.Post(() =>
        {
            if (columns != fit)
                return;
            UpdateLayout();
            int row = first / fit;
            list.ScrollIntoView(row);
            // The list guesses where a row is from the height of those it has, which goes with their width: its guess
            // moves as it lays the rows out there.
            for (int i = 0; i < 4 && list.ContainerFromIndex(row) is { } container && Math.Abs(container.Bounds.Top - scroller.Offset.Y) >= 1; i++)
            {
                wheel.ScrollTo(container.Bounds.Top);
                UpdateLayout();
            }
        }, DispatcherPriority.Send);
    }

    /// <summary>
    /// The picture of an object, if it's made, and whether it can't have one; and what's known of its model: its kind at
    /// once, what it carries as its picture's made. A tile coming into sight asks.
    /// </summary>
    internal (ObjectPicture? Picture, bool None, ObjectModelKind? Kind, ObjectFacts? Facts) PictureOf(WorldObject item)
    {
        Want();
        return pictures is null ? default : (pictures.Find(item.Asset), pictures.HasNone(item.Asset), world?.KindOf(item.Asset), pictures.FactsOf(item.Asset));
    }

    // The pictures of the tiles in sight wanted, once the tiles coming and going now have.
    private void Want()
    {
        if (wanting)
            return;
        wanting = true;
        Dispatcher.UIThread.Post(() =>
        {
            wanting = false;
            if (IsVisible)
                pictures?.Want(Tiles.Select(tile => tile.Item).OfType<WorldObject>().Select(item => item.Asset));
        }, DispatcherPriority.Background);
    }

    // On the pictures' own threads.
    private void OnMade(WorldAssetKey key, ObjectPicture? picture) => Dispatcher.UIThread.Post(() =>
    {
        foreach (ObjectTile tile in Tiles)
            if (tile.Item?.Asset == key)
                tile.Refresh();
    });

    private int IndexOf(WorldObject item)
    {
        for (int i = 0; i < found.Count; i++)
            if (ReferenceEquals(found[i], item))
                return i;
        return -1;
    }

    /// <summary>Picks an object, brought into sight.</summary>
    internal void Pick(WorldObject? item)
    {
        Picked = item;
        if (item is not null && IndexOf(item) is >= 0 and var at)
            list.ScrollIntoView(at / Columns);
        foreach (ObjectTile tile in Tiles)
            tile.Refresh();
    }

    internal void Open(WorldObject item) => OpenRequested?.Invoke(item);

    internal void Place(WorldObject item) => PlaceRequested?.Invoke(item);

    /// <summary>The map objects are placed in, as the shelf says it; none while there's none.</summary>
    public string? PlaceIn
    {
        get => place.IsVisible ? placeIn.Text : null;
        set
        {
            place.IsVisible = placeIn.IsVisible = value is not null;
            placeIn.Text = value is { Length: > LongestMap } ? $"{value[..(LongestMap - 1)]}…" : value ?? "";
            // As wide as its name, between its icon and its chevron.
            placeIn.Width = ObjectFilterButton.WidthOf(placeIn.Text) + 54;
            Fit();
        }
    }

    internal void OpenMenu(WorldObject item, Point at)
    {
        Pick(item);
        MenuRequested?.Invoke(item, at);
    }

    /// <summary>Gives the shelf the keyboard, as it's opened: to type what to look for.</summary>
    public void FocusSearch()
    {
        Search.Focus();
        Search.SelectAll();
    }

    internal void FocusTiles() => list.Focus();

    // The keyboard to the tiles, on the first if none is picked.
    private void EnterTiles()
    {
        if (found.Count == 0)
            return;
        list.Focus();
        Pick(Picked ?? found[0]);
    }

    private void OnSearchKey(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape when Search.Text is { Length: > 0 }:
                Search.Text = "";
                break;
            case Key.Escape:
                Left?.Invoke();
                break;
            case Key.Down or Key.Enter when found.Count > 0:
                EnterTiles();
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void OnListKey(object? sender, KeyEventArgs e)
    {
        int at = Picked is null ? -1 : IndexOf(Picked);
        int Page() => Math.Max(1, list.GetRealizedContainers().Count(row =>
            row.Bounds.Top >= scroller.Offset.Y && row.Bounds.Bottom <= scroller.Offset.Y + scroller.Viewport.Height)) * Columns;
        int? to = e.Key switch
        {
            Key.Left => at - 1,
            Key.Right => at + 1,
            Key.Up when at >= Columns => at - Columns,
            Key.Down => at < 0 ? 0 : at + Columns,
            Key.PageUp => at - Page(),
            Key.PageDown => at + Page(),
            Key.Home => 0,
            Key.End => found.Count - 1,
            _ => null,
        };
        if (to is { } next && found.Count > 0)
            Pick(found[Math.Clamp(next, 0, found.Count - 1)]);
        else if (e.Key == Key.Enter && Picked is { } picked)
            Place(picked);
        else if (e.Key == Key.Up)
            Search.Focus();
        else if (e.Key == Key.Escape)
            Left?.Invoke();
        else
            return;
        e.Handled = true;
    }
}

/// <summary>A row of the shelf: some of the objects found, from one on.</summary>
internal sealed record ObjectTileRow(IReadOnlyList<WorldObject> Found, int First, int Columns);

/// <summary>A row's tiles, as wide as it between them, which others' objects take the place of as the shelf scrolls.</summary>
internal sealed class ObjectTileStrip : Panel
{
    /// <summary>Those with an object: a last row can be short.</summary>
    public IEnumerable<ObjectTile> Tiles => Children.OfType<ObjectTile>().Where(tile => tile.IsVisible);

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is not ObjectTileRow row)
            return;
        while (Children.Count < row.Columns)
            Children.Add(new ObjectTile());
        for (int i = 0; i < Children.Count; i++)
        {
            WorldObject? item = i < row.Columns && row.First + i < row.Found.Count ? row.Found[row.First + i] : null;
            Children[i].IsVisible = item is not null;
            Children[i].DataContext = item;
        }
    }

    // A short last row's tiles are as wide as the others'.
    private int Columns => (DataContext as ObjectTileRow)?.Columns ?? 1;

    private double Share(double width) => width / Columns;

    protected override Size MeasureOverride(Size availableSize)
    {
        // The list measures a row it's to scroll to with no width of its own.
        double width = double.IsFinite(availableSize.Width) ? availableSize.Width : Columns * ObjectShelf.TileWidth, height = 0;
        foreach (Control tile in Children)
        {
            tile.Measure(new Size(Share(width), double.PositiveInfinity));
            height = Math.Max(height, tile.DesiredSize.Height);
        }
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double share = Share(finalSize.Width);
        for (int i = 0; i < Children.Count; i++)
        {
            double left = Math.Round(i * share);
            Children[i].Arrange(new Rect(left, 0, Math.Round((i + 1) * share) - left, finalSize.Height));
        }
        return finalSize;
    }
}

/// <summary>The place of an object's picture: as high as its width makes it, a little less than square.</summary>
internal sealed class ObjectPictureFrame : Border
{
    protected override Size MeasureOverride(Size availableSize)
    {
        double height = Math.Round(availableSize.Width * 0.925);
        base.MeasureOverride(availableSize.WithHeight(height));
        return new Size(0, height);
    }
}

/// <summary>An object on the shelf: its picture over its name, ringed as the app's picked rows are when it's the one picked.</summary>
internal sealed class ObjectTile : Border
{
    // What's behind the objects in their pictures, for a tile whose own isn't there yet.
    private static readonly IBrush Empty = new SolidColorBrush(Color.FromRgb(0x6C, 0x6E, 0x85)).ToImmutable();

    private readonly ObjectPictureFrame picture = new() { CornerRadius = Ui.Theme.InnerCorner, Background = Empty };

    private readonly TextBlock label = new()
    {
        FontFamily = Ui.Theme.MonoFont,
        FontSize = Ui.Theme.SmallFontSize,
        TextWrapping = TextWrapping.Wrap,
        LineHeight = 12,
        MinHeight = 22,
        Margin = new Thickness(1, 4, 1, 0),
    };

    private readonly LucideIcon missing = new()
    {
        IconName = "box",
        Width = 22,
        Height = 22,
        Stroke = Ui.Theme.TextDim,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        IsVisible = false,
    };

    private readonly ObjectStar star = new();
    private readonly ObjectMarks marks = new();

    private ObjectPicture? shown;
    private Bitmap? bitmap;

    // One for every tile: picking one can move another under the pointer, which takes the second click.
    private static (WorldObject? Item, long At) lastClick;

    public ObjectTile()
    {
        Padding = new Thickness(5, 3);
        BorderThickness = new Thickness(1);
        CornerRadius = Ui.Theme.ItemCorner;
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);
        picture.Child = new Panel { Children = { missing, marks, star } };
        PointerClick.Attach(star, _ =>
        {
            if (Item is { } item)
                Shelf?.ToggleFavourite(item);
        });
        Child = new StackPanel { Children = { picture, label } };
        PointerClick.Attach(this, _ => Clicked());
        PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton != MouseButton.Right || Item is not { } item || Shelf is not { } shelf)
                return;
            shelf.OpenMenu(item, e.GetPosition(shelf));
            e.Handled = true;
        };
        Refresh();
    }

    /// <summary>The object it shows: its DataContext, which another takes the place of as the shelf scrolls.</summary>
    public WorldObject? Item => DataContext as WorldObject;

    /// <summary>Whether its picture is in; for tests.</summary>
    internal bool HasPicture => bitmap is not null;

    /// <summary>Its star, which keeps it among the favourites.</summary>
    internal ObjectStar Star => star;

    /// <summary>The icons of what its model is and carries.</summary>
    internal ObjectMarks Marks => marks;

    private ObjectShelf? Shelf => this.FindAncestorOfType<ObjectShelf>();

    private void Clicked()
    {
        if (Item is not { } item || Shelf is not { } shelf)
            return;
        long now = Environment.TickCount64;
        bool twice = ReferenceEquals(lastClick.Item, item) && now - lastClick.At < 500;
        lastClick = twice ? default : (item, now);
        shelf.FocusTiles();
        shelf.Pick(item);
        if (twice)
            shelf.Open(item);
        else
            shelf.Place(item);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsPointerOverProperty)
            Refresh();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        label.Text = Item?.Name;
        if (Item is { } item)
        {
            ThemedToolTip.Set(this, item.Name);
            AutomationProperties.SetName(this, item.Name);
        }
        Refresh();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Refresh();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Show(null);
    }

    internal void Refresh()
    {
        ObjectShelf? shelf = Shelf;
        bool picked = Item is not null && ReferenceEquals(shelf?.Picked, Item);
        label.Foreground = picked ? Ui.Theme.Text : Ui.Theme.TextRow;
        Background = picked ? Ui.Theme.SelectionWash : IsPointerOver ? Ui.Theme.HoverChrome : Brushes.Transparent;
        BorderBrush = picked ? Ui.Theme.SelectionRing : Brushes.Transparent;
        (ObjectPicture? made, bool none, ObjectModelKind? kind, ObjectFacts? facts) = Item is not null && shelf is not null ? shelf.PictureOf(Item) : default;
        missing.IsVisible = none;
        marks.Show(kind, facts);
        star.On = Item is not null && shelf?.IsFavourite(Item) == true;
        Show(made);
    }

    private void Show(ObjectPicture? made)
    {
        if (ReferenceEquals(shown, made))
            return;
        shown = made;
        Bitmap? before = bitmap;
        bitmap = made is null ? null : Bitmap(made);
        picture.Background = bitmap is null ? Empty : new ImageBrush(bitmap) { Stretch = Stretch.UniformToFill };
        // A frame being drawn may still have it.
        if (before is not null)
            Dispatcher.UIThread.Post(before.Dispose, DispatcherPriority.Background);
    }

    private static unsafe Bitmap Bitmap(ObjectPicture made)
    {
        fixed (byte* pixels = made.Pixels)
            return new Bitmap(Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Opaque, (nint)pixels,
                new PixelSize(ObjectPictures.Size, ObjectPictures.Size), new Vector(96, 96), ObjectPictures.Size * 4);
    }
}

/// <summary>
/// Small icons along the bottom of an object's picture, from its left corner: what kind of file its model is in, then
/// whether it has its own collision, and lights; each says so when it's pointed at.
/// </summary>
internal sealed class ObjectMarks : StackPanel
{
    private readonly ObjectMark kind = new(), collision = new() { Icon = "brick-wall", Says = "Embedded collision" }, lights = new() { Icon = "lightbulb" };

    public ObjectMarks()
    {
        Orientation = Orientation.Horizontal;
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Bottom;
        Margin = new Thickness(4, 0, 0, 4);
        Children.AddRange([kind, collision, lights]);
        Show(null, null);
    }

    /// <summary>What the icons shown say, in order; for tests.</summary>
    internal IReadOnlyList<string> Said => [.. Children.OfType<ObjectMark>().Where(mark => mark.IsVisible).Select(mark => mark.Says)];

    /// <summary>Shows what's known of a model; nothing of what isn't.</summary>
    public void Show(ObjectModelKind? model, ObjectFacts? carries)
    {
        kind.IsVisible = model is not null;
        (kind.Icon, kind.Says) = model switch
        {
            ObjectModelKind.Fragment => ("hh-fragment", "Fragment: can break or move"),
            ObjectModelKind.DrawableDictionary => ("hh-dictionary", "Drawable dictionary"),
            _ => ("box", "Drawable"),
        };
        collision.IsVisible = carries?.Collision == true;
        lights.IsVisible = carries?.Lights > 0;
        lights.Says = carries?.Lights == 1 ? "1 light" : $"{carries?.Lights} lights";
    }
}

/// <summary>One of <see cref="ObjectMarks"/>' icons, dark round its edge as the star is.</summary>
internal sealed class ObjectMark : Panel
{
    private readonly LucideIcon edge = ObjectStar.Mark(3.4, ObjectStar.Edge), mark = ObjectStar.Mark(1.4, Ui.Theme.Text);
    private string says = "";

    public ObjectMark()
    {
        // With what's round it, so there's enough to point at.
        Width = Height = 19;
        Background = Brushes.Transparent;
        edge.Width = edge.Height = mark.Width = mark.Height = 13;
        Children.Add(edge);
        Children.Add(mark);
    }

    public string Icon
    {
        set => edge.IconName = mark.IconName = value;
    }

    /// <summary>What it says when it's pointed at.</summary>
    public string Says
    {
        get => says;
        set
        {
            if (says == value)
                return;
            says = value;
            ThemedToolTip.Set(this, value);
            AutomationProperties.SetName(this, value);
        }
    }
}

/// <summary>
/// The star in the corner of an object's picture: empty, or filled for a favourite; dark round its edge, to be seen on
/// any picture. Made a favourite, it pops as it fills, a ring going out from it.
/// </summary>
internal sealed class ObjectStar : Panel
{
    /// <summary>What's round it, to be seen on any picture.</summary>
    internal static readonly IBrush Edge = new SolidColorBrush(Color.FromArgb(0x70, 0x12, 0x13, 0x1E)).ToImmutable();

    private readonly LucideIcon edge = Mark(3.4, Edge);
    private readonly LucideIcon mark = Mark(1.5, Ui.Theme.Text);
    private readonly ObjectStarRing ring = new() { IsVisible = false, IsHitTestVisible = false };
    private bool on;

    // Which pop is going on; 0 for none.
    private int pop, pops;

    /// <summary>How long the pop takes.</summary>
    internal static readonly TimeSpan PopDuration = TimeSpan.FromMilliseconds(420);

    public ObjectStar()
    {
        // More to click than there is to see.
        Width = Height = 28;
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;
        Background = Brushes.Transparent;
        Cursor = new Cursor(StandardCursorType.Hand);
        Children.Add(ring);
        Children.Add(edge);
        Children.Add(mark);
        PropertyChanged += (_, e) =>
        {
            if (e.Property == IsPointerOverProperty)
                Refresh();
        };
        Refresh();
    }

    /// <summary>Whether it's filled.</summary>
    public bool On
    {
        get => on;
        set
        {
            if (on == value)
                return;
            on = value;
            Rest();
            Refresh();
        }
    }

    /// <summary>Whether it's popping.</summary>
    internal bool Popping => pop != 0;

    /// <summary>Pops, once it's filled.</summary>
    public void Pop()
    {
        if (!on || TopLevel.GetTopLevel(this) is not { } top || Ui.Motion.Reduced)
            return;
        int current = pop = ++pops;
        long started = Ui.MotionClock.Timestamp;
        ring.IsVisible = true;
        Draw(0);
        top.RequestAnimationFrame(Step);

        void Step(TimeSpan _)
        {
            if (current != pop)
                return;
            double progress = Ui.MotionClock.Since(started) / PopDuration;
            if (progress >= 1)
            {
                Rest();
                return;
            }
            Draw(progress);
            top.RequestAnimationFrame(Step);
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Rest();
    }

    // It grows from less than half its size to past it, and settles; the ring starts from behind it.
    private void Draw(double progress)
    {
        double left = Math.Min(1, progress / .8) - 1;
        double scale = 1 + 3.2 * left * left * left + 2.6 * left * left;
        edge.RenderTransform = mark.RenderTransform = new ScaleTransform(scale, scale);
        ring.Progress = progress;
    }

    private void Rest()
    {
        pop = 0;
        ring.IsVisible = false;
        edge.RenderTransform = mark.RenderTransform = null;
    }

    internal static LucideIcon Mark(double weight, IBrush stroke) => new()
    {
        IconName = "star", Width = 14, Height = 14, Weight = weight, Stroke = stroke, IsHitTestVisible = false,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
    };

    private void Refresh()
    {
        mark.Filled = on;
        mark.Stroke = on ? Ui.Theme.Brass : Ui.Theme.Text;
        mark.Opacity = on || IsPointerOver ? 1 : .7;
        string says = on ? "Remove from favourites" : "Add to favourites";
        ThemedToolTip.Set(this, says);
        AutomationProperties.SetName(this, says);
    }
}

/// <summary>The ring that goes out from a star as it's filled, thinner and fainter as it goes.</summary>
internal sealed class ObjectStarRing : Control
{
    private double progress;

    /// <summary>How far it has gone, of 1.</summary>
    public double Progress
    {
        get => progress;
        set
        {
            progress = value;
            InvalidateVisual();
        }
    }

    public override void Render(DrawingContext context)
    {
        double left = 1 - progress, radius = 13 - 9 * left * left * left;
        using (context.PushOpacity(left))
            context.DrawEllipse(null, new Pen(Ui.Theme.Brass, .5 + 2.5 * left), new Rect(Bounds.Size).Center, radius, radius);
    }
}
