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
/// The shelf under the world: the pictures of every object its game's maps can place, found by name. The pictures in
/// sight are the ones made (<see cref="ObjectPictures"/>), as they come into sight. A click picks an object, or the arrow
/// keys do from the search field or the shelf; a double-click or Enter opens its model.
/// </summary>
internal sealed class ObjectShelf : Border
{
    internal const double TileWidth = 118;
    internal const double PictureHeight = 98;

    private readonly ScrollViewer scroller;
    private readonly ItemsControl list;
    private readonly SmoothScrolling wheel;
    private readonly TextBlock count;
    private readonly TextBlock none;
    private WorldIndex? world;
    private ObjectPictures? pictures;
    private IReadOnlyList<WorldObject> found = [];
    private bool wanting;

    public ObjectShelf()
    {
        Background = Ui.Theme.SidebarBg;
        CornerRadius = Ui.Theme.PanelCorner;
        Margin = new Thickness(8);
        Height = 192;
        ClipToBounds = true;
        // Its tooltips can reach over the 3D view, a native window.
        WindowToolTip.SetIsEnabled(this, true);
        Search = new FlatTextField
        {
            Width = 280,
            Height = 28,
            LeadingIcon = "search",
            PlaceholderText = "Search objects",
            TrailingSpace = 48,
        };
        AutomationProperties.SetName(Search, "Search objects by name");
        count = new TextBlock
        {
            FontFamily = Ui.Theme.MonoFont,
            FontSize = 11,
            Foreground = Ui.Theme.TextFaint,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0),
            IsHitTestVisible = false,
        };
        CloseButton = new ChromeToolButton
        {
            Width = 26,
            Height = 26,
            Bordered = false,
            IconKind = "close",
            IconSize = 13,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        ThemedToolTip.Set(CloseButton, "Close  O");
        AutomationProperties.SetName(CloseButton, "Close the objects");
        CloseButton.Click += (_, _) => WorldToolSettings.Objects = false;
        var top = new Panel
        {
            Height = 44,
            Margin = new Thickness(8, 0),
            Children = { new Panel { Width = 280, HorizontalAlignment = HorizontalAlignment.Left, Children = { Search, count } }, CloseButton },
        };
        DockPanel.SetDock(top, Dock.Top);
        list = new ItemsControl
        {
            Focusable = true,
            FocusAdorner = null,
            Background = Brushes.Transparent,
            Margin = new Thickness(6, 0),
            VerticalAlignment = VerticalAlignment.Top,
            ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel { Orientation = Orientation.Horizontal }),
            ItemTemplate = new FuncDataTemplate<WorldObject>((_, _) => new ObjectTile(), supportsRecycling: true),
        };
        AutomationProperties.SetName(list, "Objects");
        scroller = new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Content = list,
        };
        if (Application.Current?.TryGetResource("QuietBothScrollViewer", null, out object? theme) == true)
            scroller.Theme = (ControlTheme)theme!;
        wheel = SmoothScrolling.Attach(scroller, sideways: true);
        none = new TextBlock
        {
            FontFamily = Ui.Theme.UiFont,
            FontSize = Ui.Theme.FontSize,
            Foreground = Ui.Theme.TextDim,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 30),
            IsVisible = false,
        };
        Child = new DockPanel { Children = { top, new Panel { Children = { scroller, none } } } };
        Search.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty)
                Find();
        };
        Search.KeyDown += OnSearchKey;
        list.KeyDown += OnListKey;
        PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty)
                ShowWorld();
        };
    }

    /// <summary>Asks for an object's model to be opened.</summary>
    public event Action<WorldObject>? OpenRequested;

    /// <summary>Asks for an object's menu, at a point of the shelf.</summary>
    public event Action<WorldObject, Point>? MenuRequested;

    /// <summary>Escape with nothing left to clear: the keyboard goes back to the world.</summary>
    public event Action? Left;

    /// <summary>The search field.</summary>
    internal FlatTextField Search { get; }

    /// <summary>The button that closes it.</summary>
    internal ChromeToolButton CloseButton { get; }

    /// <summary>The object picked; none before one is, or once the search leaves it out.</summary>
    public WorldObject? Picked { get; private set; }

    /// <summary>The objects the search found, in order.</summary>
    internal IReadOnlyList<WorldObject> Found => found;

    /// <summary>What it says in the tiles' place when it finds none; for tests.</summary>
    internal string? Nothing => none.IsVisible ? none.Text : null;

    /// <summary>The tiles drawn, from the left.</summary>
    internal IReadOnlyList<ObjectTile> Tiles => [.. list.GetRealizedContainers().OrderBy(list.IndexFromContainer)
        .OfType<ContentPresenter>().Select(place => place.Child).OfType<ObjectTile>()];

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
            Picked = null;
            Find();
            ShowWorld();
        }
    }

    // The pictures' threads and renderer are only made once the shelf is seen.
    private void ShowWorld()
    {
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

    private void Find()
    {
        found = world is null ? [] : WorldObjectSearch.Find(world.Objects, Search.Text ?? "");
        if (Picked is not null && !found.Contains(Picked))
            Picked = null;
        wheel.ScrollTo(0);
        list.ItemsSource = found;
        count.Text = found.Count.ToString("N0", CultureInfo.CurrentCulture);
        none.IsVisible = found.Count == 0 && world is not null;
        none.Text = $"No object is called “{Search.Text?.Trim()}”";
    }

    /// <summary>The picture of an object, if it's made, and whether it can't have one; a tile coming into sight asks.</summary>
    internal (ObjectPicture? Picture, bool None) PictureOf(WorldObject item)
    {
        Want();
        return pictures is null ? default : (pictures.Find(item.Asset), pictures.HasNone(item.Asset));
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
            wheel.EnsureVisible(at * TileWidth, (at + 1) * TileWidth + list.Margin.Left + list.Margin.Right);
        foreach (ObjectTile tile in Tiles)
            tile.Refresh();
    }

    internal void Open(WorldObject item) => OpenRequested?.Invoke(item);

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
                list.Focus();
                Pick(Picked ?? found[0]);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void OnListKey(object? sender, KeyEventArgs e)
    {
        int at = Picked is null ? -1 : IndexOf(Picked), page = Math.Max(1, (int)(scroller.Viewport.Width / TileWidth));
        int? to = e.Key switch
        {
            Key.Left => at - 1,
            Key.Right => at + 1,
            Key.PageUp => at - page,
            Key.PageDown => at + page,
            Key.Home => 0,
            Key.End => found.Count - 1,
            _ => null,
        };
        if (to is { } next && found.Count > 0)
            Pick(found[Math.Clamp(next, 0, found.Count - 1)]);
        else if (e.Key == Key.Enter && Picked is { } picked)
            Open(picked);
        else if (e.Key == Key.Up)
            Search.Focus();
        else if (e.Key == Key.Escape)
            Left?.Invoke();
        else
            return;
        e.Handled = true;
    }
}

/// <summary>An object on the shelf: its picture over its name, ringed as the app's picked rows are when it's the one picked.</summary>
internal sealed class ObjectTile : Border
{
    // What's behind the objects in their pictures, for a tile whose own isn't there yet.
    private static readonly IBrush Empty = new SolidColorBrush(Color.FromRgb(0x6C, 0x6E, 0x85)).ToImmutable();

    private readonly Border picture = new() { Height = ObjectShelf.PictureHeight, CornerRadius = Ui.Theme.InnerCorner, Background = Empty };

    private readonly TextBlock label = new()
    {
        FontFamily = Ui.Theme.MonoFont,
        FontSize = Ui.Theme.SmallFontSize,
        TextTrimming = Ui.Theme.NameTrimming,
        Margin = new Thickness(1, 6, 1, 0),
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

    private ObjectPicture? shown;
    private Bitmap? bitmap;

    // One for every tile: picking one can move another under the pointer, which takes the second click.
    private static (WorldObject? Item, long At) lastClick;

    public ObjectTile()
    {
        Width = ObjectShelf.TileWidth;
        Padding = new Thickness(5);
        BorderThickness = new Thickness(1);
        CornerRadius = Ui.Theme.ItemCorner;
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);
        picture.Child = missing;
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
        label.Text = Item is null ? "" : WorldObjectSearch.Short(Item.Name);
        label.Foreground = picked ? Ui.Theme.Text : Ui.Theme.TextRow;
        Background = picked ? Ui.Theme.SelectionWash : IsPointerOver ? Ui.Theme.HoverChrome : Brushes.Transparent;
        BorderBrush = picked ? Ui.Theme.SelectionRing : Brushes.Transparent;
        (ObjectPicture? made, bool none) = Item is not null && shelf is not null ? shelf.PictureOf(Item) : default;
        missing.IsVisible = none;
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
