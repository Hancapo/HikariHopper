using System.ComponentModel;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Hikari;
using HikariHopper.Core;
using HikariHopper.Rendering.World;
using HikariHopper.ViewModels;

namespace HikariHopper.Views;

/// <summary>
/// A game's world, on its tab's World side (<see cref="ExplorerViewModel.InWorld"/>): the 3D view, under the address row
/// and over the status bar, with a camera that flies (W A S D, Q and E down and up, drag to look, wheel for speed; with
/// the tools shown, a tap on W or S takes one instead). It
/// starts where the tab's camera was left (<see cref="ExplorerViewModel.WorldSpot"/>) and says where it is as it moves.
/// One view serves every tab, as the files' views do, moving its camera to the tab shown. Until the game's world index is
/// ready, the loading screen shows in its place: the train, what the index is doing, "Preparing the world" and how far
/// it has got; the world opens by itself when it's done, and once the GPU's shaders, compiling since the app started,
/// are ready too ("Compiling shaders" meanwhile). Then it streams in around the camera (<see cref="WorldStreamer"/>):
/// the whole map through its lowest levels of detail, the detail near the camera. On the Files side it pauses, keeping
/// what it streamed.
/// <para>
/// The viewport is a native window, which covers whatever the main window draws over it: it hides while a dialog or a
/// menu drawn in the window is open over it, or the tab's loading cover is up. The title bar's menus and the sheets
/// (Settings among them) open over it in windows of their own (<see cref="MenuRow"/>, <see cref="ModalOverlay"/>), so it
/// keeps drawing under them.
/// </para>
/// </summary>
internal sealed partial class WorldView : UserControl
{
    /// <summary>How often the camera's spot is told to the tab: the coordinates and the Back and Forward stop.</summary>
    internal static TimeSpan FollowInterval { get; set; } = TimeSpan.FromMilliseconds(250);

    /// <summary>How long the viewport waits to come back once what covered it closed, so its closing isn't cut.</summary>
    internal static TimeSpan SettleTime { get; set; } = TimeSpan.FromMilliseconds(150);

    /// <summary>When the GPU's pipelines are ready (<see cref="Rendering.GpuDevice.Ready"/>); tests give their own.</summary>
    internal static Func<Task> GpuReady { get; set; } = () => Rendering.GpuDevice.Ready;

    // What's shown around the camera when it's placed: its fly speed and zoom limits follow it.
    private const float Reach = 20;

    private readonly DispatcherTimer follow;
    private ExplorerViewModel? bridge;
    private TopLevel? top;
    private int shownRequest;
    private WorldStreamer? streamer;
    // Why the 3D view stopped, shown over it in place of its last frame; none while it draws.
    private string? viewFailure;
    private WorldIndex? streamed;
    // The toolbar over the top of the view, its tools down the left and the strip at its foot, each a window of its own
    // over the viewport.
    private readonly ViewportOverlay toolbarOverlay;
    private readonly ViewportOverlay toolsOverlay;
    private readonly ViewportOverlay stripOverlay;
    // The view's middle, marked while the mouse looks round with no button held.
    private readonly ViewportOverlay crosshair;
    // How fast the camera flies, and whether that's still to be saved; shown for a moment as the wheel changes it.
    private float flySpeed = CameraSettings.Speed;
    private bool speedChanged;
    private readonly TextBlock speedText = new() { FontFamily = Hikari.Theme.MonoFont, FontSize = Hikari.Theme.FontSize, Foreground = Hikari.Theme.Text };
    private readonly ViewportOverlay speedOverlay;
    private readonly DispatcherTimer speedShown;

    // The session's moves, for undo and redo; and the move gizmo: the handle under the pointer, the one a press took, and
    // where it took it (the gizmo then, the point on its handle, and the transform it stood over).
    private readonly Rendering.WorldEditHistory edits = new();
    private Rendering.GizmoHandle hovered, taken;
    private Rendering.ITransformGizmo? takenGizmo;
    private Rendering.GizmoPress takenPress;
    private float? takenStep;
    private Matrix4x4 takenTransform;
    // What's dragged: each placement picked, where it stood then and the move it had.
    private (Rendering.WorldPick Pick, Matrix4x4? Move)[] takenPicks = [];
    private (int X, int Y)? hoverPointer, dragPointer;
    private bool gizmoShown;
    // The gizmo's triangles last uploaded: the same again, with the camera and the placement still, go up no more.
    private Rendering.ViewportVertex[] gizmoTriangles = [];
    private string? selectionName;
    // The GPU's pipelines, compiling in the background since the app started: until they're done, a viewport would wait
    // for them on the UI thread, which would stop the whole window. The loading screen stays up meanwhile.
    private Task? shaders;

    public WorldView()
    {
        Viewport = new ViewportHost { FreeCamera = true, World = true, PerformanceOverlayLeft = mapsTab.Width + Hikari.Theme.ToolStripInset };
        // Settings and the other sheets open over it in a pane of their own, so it keeps drawing under them.
        ModalOverlay.SetKeepsDrawing(Viewport, true);
        Viewport.Drawing += (renderer, seconds) =>
        {
            streamer?.Update(renderer, seconds, bridge?.WorldHours ?? Rendering.DayCycle.DefaultHours);
            CarryAlong(renderer);
            DrawGizmo(renderer);
            DrawDial(renderer, seconds);
        };
        Viewport.HandlePressed = PressGizmo;
        Viewport.HandleDragged = (x, y) => dragPointer = (x, y);
        Viewport.HandleReleased = ReleaseGizmo;
        Viewport.PointerMoved = (x, y) => hoverPointer = (x, y);
        Viewport.CommandPressed += (key, shift) =>
        {
            if (key == 'Z' && !shift)
                Undo();
            else if (key == 'Y' || key == 'Z' && shift)
                Redo();
            else if (key == 'D' && !shift)
                Duplicate(Picks);
            else if (key == 'S' && bridge is { MapsUnsaved: > 0 })
                _ = SaveMapsDialog.Save(this, maps, direct: true);
        };
        Viewport.Failed += error =>
        {
            viewFailure = error.Message;
            Refresh();
        };
        Viewport.PixelClicked += PickAt;
        Viewport.EscapePressed += () =>
        {
            if (Carrying)
                StopPlacing();
            else if (!Viewport.ReleaseLook())
                ClearSelection();
        };
        Toolbar = new WorldToolbar();
        Toolbar.MoveRequested += () =>
        {
            if (Moving)
                StopPlacing();
            else
                StartMoving();
        };
        Viewport.SpeedChanged += ShowSpeed;
        ApplyCamera();
        Strip = new WorldValuesStrip();
        browserTab.Click += (_, _) => Shortcut('O');
        mapsTab.Click += (_, _) => Shortcut('M');
        propertiesTab.Click += (_, _) => Shortcut('P');
        BrowserOverlay = browserTab.Over(Viewport);
        MapsOverlay = mapsTab.Over(Viewport);
        PropertiesOverlay = propertiesTab.Over(Viewport);
        toolbarOverlay = new ViewportOverlay(Viewport, Toolbar, left: null, top: Hikari.Theme.ToolStripInset);
        toolsOverlay = new ViewportOverlay(Viewport, Toolbar.Tools, left: Hikari.Theme.ToolStripInset);
        speedOverlay = new ViewportOverlay(Viewport, new Border
        {
            Background = Hikari.Theme.InsetBg, BorderBrush = Hikari.Theme.BorderHard, BorderThickness = new Thickness(1), CornerRadius = Hikari.Theme.ControlCorner,
            Padding = new Thickness(12, 6), IsHitTestVisible = false, Child = speedText,
        }, left: null, bottom: Hikari.Theme.ToolStripInset);
        speedShown = new DispatcherTimer { Interval = SpeedShown };
        speedShown.Tick += (_, _) => HideSpeed();
        crosshair = new ViewportOverlay(Viewport, Crosshair(), left: null);
        Viewport.LookHeldChanged += () => Dispatcher.UIThread.Post(() => crosshair.IsWanted = Viewport.LookHeld);
        stripOverlay = new ViewportOverlay(Viewport, Strip, left: null, bottom: Hikari.Theme.ToolStripInset) { BottomLeftTab = BrowserOverlay };
        foreach (ViewportOverlay buttons in new[] { toolbarOverlay, toolsOverlay, BrowserOverlay, MapsOverlay, PropertiesOverlay })
            buttons.LeavesKeyboard = true;
        Viewport.ShortcutPressed += Shortcut;
        Pattern = new RailPattern { IsRunning = false };
        Loading = new LoadingOverlay { Background = Avalonia.Media.Brushes.Transparent, Detail = "Preparing the world" };
        Cover = new Panel
        {
            IsVisible = false,
            Background = Hikari.Theme.WindowBg,
            Children =
            {
                Pattern,
                new Border
                {
                    Width = 640,
                    Height = 320,
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                    IsHitTestVisible = false,
                    Background = Hikari.Theme.RailPatternClearing,
                },
                Loading,
            },
        };
        Shelf = new ObjectShelf();
        drawer = new BottomDrawer(Shelf, ObjectShelf.LeastHeight) { OpenHeight = WorldToolSettings.ObjectsHeight };
        drawer.Moved += Viewport.DrawNow;
        drawer.Resized += height => WorldToolSettings.ObjectsHeight = (int)height;
        Shelf.Left += Viewport.FocusViewport;
        Shelf.OpenRequested += OpenObject;
        Shelf.MenuRequested += OpenObjectMenu;
        SetUpMaps();
        DockPanel.SetDock(MapsPanel, Dock.Left);
        DockPanel.SetDock(Properties, Dock.Right);
        DockPanel.SetDock(drawer, Dock.Bottom);
        // The panels and their tabs share one outline. Keep the gutter outside, leaving the joins square.
        var frame = new RoundedClip
        {
            Margin = WorkspaceView.PanelMargin,
            Radius = Hikari.Theme.PanelRadius,
            Child = new DockPanel { Children = { MapsPanel, Properties, drawer, Viewport } },
        };
        Content = new Panel { Children = { frame, Cover } };
        Viewport.SizeChanged += (_, _) =>
        {
            FitSideTabs();
            // The native view draws its own exposed corners. With the drawer up, the side tabs
            // cover the top corners and the view meets the drawer along a straight edge.
            bool fullHeight = drawer.Bounds.Height == 0;
            Viewport.RoundCorners(Hikari.Theme.PanelRadius, left: fullHeight && !MapsPanel.IsVisible,
                right: fullHeight && !Properties.IsVisible);
        };
        Background = Hikari.Theme.WindowBg;
        Viewport.Started += _ =>
        {
            if (viewFailure is not null)
            {
                viewFailure = null;
                Refresh();
            }
            Place();
            PutPlaced();
            Viewport.SetTime(bridge?.WorldHours ?? Rendering.DayCycle.DefaultHours);
        };
        Viewport.KeyForwarded += key =>
        {
            switch (key)
            {
                case "F6":
                    bridge?.ToggleFace();
                    break;
                case "Alt+Left":
                    bridge?.GoBack();
                    break;
                case "Alt+Right":
                    bridge?.GoForward();
                    break;
            }
        };
        follow = new DispatcherTimer { Interval = FollowInterval };
        follow.Tick += (_, _) => Follow();
        AttachedToVisualTree += (_, _) =>
        {
            top = TopLevel.GetTopLevel(this);
            ModalOverlay.StackChanged += OnCoversChanged;
            Hikari.RetroMenu.OpenMenusChanged += OnMenusChanged;
            WorldToolSettings.Changed += OnToolsChanged;
            CameraSettings.Changed += ApplyCamera;
            ApplyCamera();
            if (shaders is null)
            {
                shaders = GpuReady();
                if (!shaders.IsCompleted)
                    shaders.ContinueWith(_ => Dispatcher.UIThread.Post(Refresh), TaskScheduler.Default);
            }
            Refresh();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            ModalOverlay.StackChanged -= OnCoversChanged;
            Hikari.RetroMenu.OpenMenusChanged -= OnMenusChanged;
            WorldToolSettings.Changed -= OnToolsChanged;
            CameraSettings.Changed -= ApplyCamera;
            BrowserOverlay.Hide();
            MapsOverlay.Hide();
            PropertiesOverlay.Hide();
            toolbarOverlay.Hide();
            toolsOverlay.Hide();
            HideSpeed();
            crosshair.Hide();
            stripOverlay.Hide();
            follow.Stop();
            top = null;
            Stream(null);
        };
    }

    /// <summary>The 3D view.</summary>
    internal ViewportHost Viewport { get; }

    /// <summary>The toolbar over the view's top and left, while it's switched on (<see cref="WorldToolSettings.Toolbar"/>).</summary>
    internal WorldToolbar Toolbar { get; }

    /// <summary>The strip at the view's foot, with the toolbar while something is selected: what it is, and the tool's values.</summary>
    internal WorldValuesStrip Strip { get; }

    /// <summary>The toolbar's window over the viewport; for tests.</summary>
    internal ViewportOverlay ToolbarOverlay => toolbarOverlay;

    /// <summary>The window of the toolbar's tools, at the view's left; for tests.</summary>
    internal ViewportOverlay ToolsOverlay => toolsOverlay;

    /// <summary>The window that says how fast the camera flies; for tests.</summary>
    internal ViewportOverlay SpeedOverlay => speedOverlay;

    // How long the speed stays on the view after the wheel last changed it.
    private static readonly TimeSpan SpeedShown = TimeSpan.FromSeconds(1.2);

    // White over a dark edge, to show over a bright sky; the pointer goes through it.
    private static Panel Crosshair()
    {
        static LucideIcon Mark(double weight, Avalonia.Media.IBrush ink) => new() { IconName = "plus", Width = 20, Height = 20, Weight = weight, Stroke = ink };
        return new Panel
        {
            IsHitTestVisible = false,
            Children = { Mark(4, new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Avalonia.Media.Colors.Black, .45)), Mark(1.6, Avalonia.Media.Brushes.White) },
        };
    }

    private void ShowSpeed(float speed)
    {
        (flySpeed, speedChanged) = (speed, true);
        speedText.Text = speed.ToString(speed < 10 ? "0.#" : "0", System.Globalization.CultureInfo.InvariantCulture) + " m/s";
        speedOverlay.MoveFromFoot(Hikari.Theme.ToolStripInset + (stripOverlay.IsWanted ? Strip.Bounds.Height + Hikari.Theme.ToolStripInset : 0));
        speedOverlay.IsWanted = true;
        speedShown.Stop();
        speedShown.Start();
    }

    private void HideSpeed()
    {
        speedShown.Stop();
        speedOverlay.IsWanted = false;
    }

    // The camera as Settings has it.
    private void ApplyCamera()
    {
        if (!speedChanged)
            Viewport.FreeSpeed = flySpeed = CameraSettings.Speed;
        Viewport.Boost = CameraSettings.Boost;
        Viewport.FieldOfView = CameraSettings.FieldOfView;
        Viewport.LookScale = CameraSettings.Sensitivity / 100;
        Viewport.LookAlways = CameraSettings.LookAlways && bridge is { InWorld: true };
    }

    /// <summary>The strip's window over the viewport; for tests.</summary>
    internal ViewportOverlay StripOverlay => stripOverlay;

    /// <summary>The shelf of the game's objects, which slides up under the view (<see cref="WorldToolSettings.Objects"/>).</summary>
    internal ObjectShelf Shelf { get; }

    internal ViewportOverlay BrowserOverlay { get; }
    internal ViewportOverlay MapsOverlay { get; }
    internal ViewportOverlay PropertiesOverlay { get; }
    private readonly ViewportPanelTab browserTab = new(Dock.Bottom, ObjectShelf.Title, "box");
    private readonly ViewportPanelTab mapsTab = new(Dock.Left, "Project", "package");
    private readonly ViewportPanelTab propertiesTab = new(Dock.Right, "Inspector", "hh-properties");
    private readonly BottomDrawer drawer;

    /// <summary>The loading screen, shown while the world's index is made.</summary>
    internal Panel Cover { get; }

    /// <summary>The loading screen's train and caption.</summary>
    internal LoadingOverlay Loading { get; }

    private RailPattern Pattern { get; }

    private DropdownWindow? menu;

    /// <summary>The right click's menu, while it's open.</summary>
    internal DropdownWindow? Menu => menu;

    /// <summary>
    /// A left click picks the placement under a pixel of the view and outlines it (nothing there outlines nothing), or
    /// with Ctrl or Shift adds it to what's picked, or leaves it out; a right click leaves what's picked as it is and
    /// opens its menu there, none with nothing picked.
    /// </summary>
    private void PickAt(int x, int y, bool right, bool adds)
    {
        if (bridge is not { InWorld: true } model || Viewport.Renderer is not { } renderer)
            return;
        if (Carrying)
        {
            if (right)
                StopPlacing();
            else
                PlaceHere();
            return;
        }
        if (!right)
        {
            ReleaseGizmo();
            Rendering.WorldPick? under = renderer.PickWorldAt(x, y);
            if (!adds)
            {
                renderer.PickWorld(under);
                ShowTools();
            }
            else if (under is not null)
            {
                Toggle(under);
            }
            return;
        }
        double scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var at = new Point(x / scale, y / scale);
        if (Picks.Count > 1)
            OpenMenu(at);
        else if (renderer.WorldPicked is { } picked && Describe(picked) is { } placement)
            OpenMenu(placement, at, picked);
    }

    /// <summary>The menu of several placements picked, at a point of the view.</summary>
    internal void OpenMenu(Point at)
    {
        if (bridge is not { } model)
            return;
        Rendering.WorldPick[] picks = [.. Picks];
        PlacedObject[] own = Own();
        int among = own.Select(placed => placed.Map).Distinct().Count();
        string from = own.Length < picks.Length ? "" : among == 1 ? $"in {own[0].Map?.Name}" : $"in {among} maps";
        uint[] closed = [.. picks.Where(pick => CanOpenMap(pick) && maps!.FindGame(pick.Node.Id.Map) is null).Select(pick => pick.Node.Id.Map).Distinct()];
        OpenMenu(Viewport, at, Several, from, items =>
        {
            if (closed.Length > 0)
            {
                items.Item(MapIcon, closed.Length == 1 ? "Edit their YMAP" : "Edit their YMAPs", () => maps!.Together(() =>
                {
                    foreach (uint map in closed)
                        OpenGameMap(map);
                }), ink: MapInk);
                items.Separator();
            }
            if (own.Length > 0 || picks.Any(CanOpenMap))
            {
                items.Item("hh-duplicate", "Duplicate", () => Duplicate(picks));
                items.Item("trash-2", "Delete", () => Delete(picks));
                items.Separator();
            }
            items.Item("copy", "Copy names", () => model.CopyWorldText(string.Join(Environment.NewLine, picks.Select(pick => Describe(pick)?.Name).OfType<string>()), "names"));
        });
    }

    private static string MapIcon => MapsPanel.IconOf(ProjectFileKind.Map);

    private static Avalonia.Media.IBrush MapInk => MapsPanel.InkOf(ProjectFileKind.Map);

    // What several placements picked are called together.
    private string Several => $"{Picks.Count:N0} objects";

    private void ClearSelection()
    {
        if (bridge is not { InWorld: true } || Covered || menu is not null || Viewport.Renderer is not { WorldPicked: not null } renderer)
            return;
        // Finish any drag while its placement is still known, so the edit stays undoable.
        ReleaseGizmo();
        renderer.PickWorld(null);
        ShowTools();
    }

    /// <summary>
    /// A picked placement's menu at a point of the view, over the viewport: its name and where it's from, then opening its
    /// model and its map to change, what's done to it, and what's seldom wanted of it in submenus.
    /// </summary>
    internal void OpenMenu(WorldPlacement placement, Point at, Rendering.WorldPick? picked = null)
    {
        if (bridge is not { } model)
            return;
        OpenMenu(Viewport, at, placement.Name, placement.Detail, items =>
        {
            WorldFile? file = placement.Model, map = placement.Map;
            items.Item("box", "Open model", () => OpenModel(model, file!), file is not null);
            if (picked is not null && CanOpenMap(picked))
                items.Item(MapIcon, "Edit YMAP", () => OpenGameMap(picked.Node.Id.Map), maps!.FindGame(picked.Node.Id.Map) is null, ink: MapInk);
            items.Separator();
            if (picked is not null && (Own().Length > 0 || CanOpenMap(picked)))
            {
                items.Item("hh-duplicate", "Duplicate", () => Duplicate([picked]));
                items.Item("trash-2", "Delete", () => Delete([picked]));
                items.Separator();
            }
            items.Submenu("copy", "Copy", copies =>
            {
                copies.Item("copy", "Name", () => model.CopyWorldText(placement.Name, "name"));
                copies.Item("copy", "Coordinates", () => model.CopyWorldText(placement.Coordinates, "coordinates"));
            });
            if (file is { Loose: true })
                items.Item("external-link", "Show in Explorer", () => Reveal(file.Path, select: true));
            else
                items.Submenu("folder", "Show in Files", files =>
                {
                    files.Item("box", "Model", () => model.ShowWorldFile(file!), file is not null, Path.GetExtension(file?.Path) ?? "");
                    files.Item(MapIcon, MapsPanel.NameOf(ProjectFileKind.Map), () => model.ShowWorldFile(map!), map is not null, Path.GetExtension(map?.Path) ?? "", MapInk);
                }, file is not null || map is not null);
        });
    }

    // An object of the shelf's: its model, as the game's files have it.
    private WorldFile? ModelOf(WorldObject item) => streamed?.Locate(item.Asset.Hash, item.Asset.Extension);

    private void OpenObject(WorldObject item)
    {
        if (ModelOf(item) is { } file && bridge is { } model)
            OpenModel(model, file);
    }

    // A model's file in a tab of its own: one of the project's as it opens from its panel.
    private void OpenModel(ExplorerViewModel model, WorldFile file)
    {
        if (!file.Loose)
            model.OpenWorldModel(file);
        else if (model.OpenProjectFile(file.Path, maps?.Project?.Folder ?? Path.GetDirectoryName(file.Path)!) is { } problem)
            maps?.Say(problem, failed: true);
    }

    private void AddModelItems(MenuItems items, ExplorerViewModel model, WorldFile? file)
    {
        items.Item("box", "Open model", () => OpenModel(model, file!), file is not null);
        if (file is { Loose: true })
            items.Item("external-link", "Show model in Explorer", () => Reveal(file.Path, select: true));
        else
            items.Item("folder", "Show model in Files", () => model.ShowWorldFile(file!), file is not null);
    }

    private void OpenObjectMenu(WorldObject item, Point at)
    {
        if (bridge is not { } model)
            return;
        WorldFile? file = ModelOf(item);
        OpenMenu(Shelf, at, item.Name, string.Join(" · ", new[] { file?.Name, item.File }.Where(name => name is { Length: > 0 })), items =>
        {
            AddModelItems(items, model, file);
            items.Separator();
            items.Item("star", Shelf.IsFavourite(item) ? "Remove from favourites" : "Add to favourites", () => Shelf.ToggleFavourite(item));
            items.Item("copy", "Copy name", () => model.CopyWorldText(item.Name, "name"));
        });
    }

    // What a menu's rows are added with.
    private sealed class MenuItems(StackPanel rows, Action close)
    {
        public void Separator() => rows.Children.Add(new RetroMenuSeparator());

        // One with rows of its own, beside it.
        public void Submenu(string icon, string text, Action<MenuItems> fill, bool enabled = true)
        {
            var row = new MenuRowItem(icon, text, "", opens: true) { IsEnabled = enabled };
            rows.Children.Add(row);
            DropdownWindow.Cascade(rows, row, () =>
            {
                var body = new StackPanel { Margin = Hikari.Theme.MenuInset, MinWidth = 150 };
                fill(new MenuItems(body, close));
                return body;
            });
        }

        public void Item(string icon, string text, Action action, bool enabled = true, string key = "", Avalonia.Media.IBrush? ink = null)
        {
            var row = new MenuRowItem(icon, text, key, ink: ink) { IsEnabled = enabled };
            row.Triggered += () =>
            {
                close();
                action();
            };
            rows.Children.Add(row);
        }
    }

    // A menu over the view at a point of a control: what it's for, its name over a line of its own, then its rows.
    private void OpenMenu(Control over, Point at, string name, string detail, Action<MenuItems> fill)
    {
        menu?.Close();
        var items = new StackPanel { Margin = Hikari.Theme.MenuInset, MinWidth = 220, Children = { MenuHeader(name, detail) } };
        var rows = new MenuItems(items, () => menu?.Close());
        rows.Separator();
        fill(rows);
        menu = DropdownWindow.OpenAt(over, at, items);
        if (menu is not null)
            menu.Closed += (_, _) => menu = null;
    }

    /// <summary>What a menu is for, over its rows: a name, and a line about it.</summary>
    internal static Control MenuHeader(string name, string detail) => new StackPanel
    {
        Margin = new Thickness(10, 6, 10, 6),
        Spacing = 2,
        Children =
        {
            new TextBlock
            {
                Text = name,
                FontFamily = Hikari.Theme.UiFont,
                FontSize = Hikari.Theme.FontSize,
                FontWeight = Avalonia.Media.FontWeight.SemiBold,
                Foreground = Hikari.Theme.Text,
            },
            new TextBlock
            {
                Text = detail,
                FontFamily = Hikari.Theme.MonoFont,
                FontSize = Hikari.Theme.SmallFontSize,
                Foreground = Hikari.Theme.TextDim,
            },
        },
    };

    /// <summary>What streams the world in, once its index is ready; none before, or without a world.</summary>
    internal WorldStreamer? Streamer => streamer;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (bridge is not null)
        {
            Follow();
            bridge.PropertyChanged -= OnBridgePropertyChanged;
            bridge.WorldSpotRequested -= OnWorldSpotRequested;
        }
        bridge = DataContext as ExplorerViewModel;
        if (bridge is not null)
        {
            bridge.PropertyChanged += OnBridgePropertyChanged;
            bridge.WorldSpotRequested += OnWorldSpotRequested;
            // Another tab: its camera where it left it, at its time of day.
            Place();
            Viewport.SetTime(bridge.WorldHours);
        }
        Refresh();
        ShowWeather();
    }

    private void OnBridgePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ExplorerViewModel.InWorld):
                if (bridge?.InWorld == true)
                    Place();
                Refresh();
                break;
            case nameof(ExplorerViewModel.GameLoading):
            case nameof(ExplorerViewModel.WorldReady):
            case nameof(ExplorerViewModel.WorldPreparing):
            case nameof(ExplorerViewModel.WorldStage):
            case nameof(ExplorerViewModel.WorldProgress):
            case nameof(ExplorerViewModel.WorldFailure):
                Refresh();
                break;
            case nameof(ExplorerViewModel.WorldHours):
                Viewport.SetTime(bridge!.WorldHours);
                break;
            case nameof(ExplorerViewModel.WorldWeather):
                ShowWeather();
                break;
        }
    }

    private void OnWorldSpotRequested(object? sender, EventArgs e) => Place();

    private void OnToolsChanged()
    {
        ReadPlacementMode();
        bool switched = objects != WorldToolSettings.Objects;
        objects = WorldToolSettings.Objects;
        drawer.OpenHeight = WorldToolSettings.ObjectsHeight;
        Properties.Use(maps?.Edition.Game.Module.MapFormat(maps.Edition));
        if (streamed is not null)
            ShowMapGroups(streamed);
        ShowTools(slide: switched);
        if (!switched)
            return;
        // The shelf opened takes the keyboard, to type what to look for; closed, the view has it again.
        if (drawer.Shown)
        {
            // It brings the maps its objects are placed in: opened later, their panel would move what's being clicked.
            if (maps is not null)
                WorldToolSettings.Maps = true;
            Shelf.FocusSearch();
        }
        else if (bridge is { InWorld: true })
            Viewport.FocusViewport();
    }

    // Whether the shelf was switched on, as last seen.
    private bool objects = WorldToolSettings.Objects;

    /// <summary>
    /// A key pressed in the view: T shows or hides the toolbar, O the Asset Browser, M the panel of maps and P the properties;
    /// R turns over what's placed on a surface; with the toolbar shown, 1 to 4 take a tool and F frames what's selected. W, A, S, D, Q and E fly the
    /// camera, W and S when held rather than tapped.
    /// </summary>
    internal void Shortcut(char key)
    {
        if (bridge is not { InWorld: true })
            return;
        if (key == 'R' && pieceEnds.Length > 1)
        {
            entry = (entry + 1) % pieceEnds.Length;
            return;
        }
        if (key == 'R' && TurnOver())
            return;
        if (key == 'T')
        {
            WorldToolSettings.Toolbar = !WorldToolSettings.Toolbar;
            return;
        }
        if (key == 'O' && HasObjects)
        {
            WorldToolSettings.Objects = !WorldToolSettings.Objects;
            return;
        }
        if (key == 'M' && maps is not null)
        {
            WorldToolSettings.Maps = !WorldToolSettings.Maps;
            return;
        }
        if (key == 'P' && maps is not null)
        {
            WorldToolSettings.Properties = !WorldToolSettings.Properties;
            return;
        }
        if (!WorldToolSettings.Toolbar)
            return;
        switch (key)
        {
            case >= '1' and <= '4':
                WorldToolSettings.Tool = (WorldTool)(key - '1');
                break;
            // Blender's keys; while something follows the pointer, the letters fly the camera.
            case 'G' when !Carrying && WorldToolSettings.Tool == WorldTool.Move && Picks.Count > 0:
                StartMoving();
                break;
            case 'W' or 'G' or 'R' or 'S' when !Carrying:
                WorldToolSettings.Tool = key switch { 'G' => WorldTool.Move, 'R' => WorldTool.Rotate, 'S' => WorldTool.Scale, _ => WorldTool.Select };
                break;
            case 'F':
                FrameSelection();
                break;
        }
    }

    /// <summary>
    /// Shows the toolbar over the view while it's switched on and, with a placement picked, the strip that names it; and
    /// the shelf of objects under it, sliding there with <paramref name="slide"/>.
    /// </summary>
    private void ShowTools(bool slide = false)
    {
        Rendering.WorldPick? picked = Viewport.Renderer?.WorldPicked;
        selectionName = picked is null ? null : Picks.Count > 1 ? Several : Describe(picked)?.Name;
        if (Carrying && bridge is not { InWorld: true })
            StopPlacing();
        bool world = bridge is { InWorld: true, WorldReady: true } && !Cover.IsVisible;
        MapsOverlay.IsWanted = PropertiesOverlay.IsWanted = world && maps is not null;
        MapsPanel.IsVisible = MapsOverlay.IsWanted && WorldToolSettings.Maps;
        mapsTab.IsChecked = MapsPanel.IsVisible;
        MapsPanel.Show(Own());
        Properties.IsVisible = PropertiesOverlay.IsWanted && WorldToolSettings.Properties;
        propertiesTab.IsChecked = Properties.IsVisible;
        Shelf.BorderThickness = new Thickness(MapsPanel.IsVisible ? 1 : 0, 0, Properties.IsVisible ? 1 : 0, 0);
        ShowValues();
        bool shown = WorldToolSettings.Toolbar && bridge is { InWorld: true };
        BrowserOverlay.IsWanted = world && HasObjects;
        drawer.Show(BrowserOverlay.IsWanted && WorldToolSettings.Objects, slide);
        browserTab.IsChecked = drawer.Shown;
        toolbarOverlay.IsWanted = toolsOverlay.IsWanted = shown;
        Viewport.ToolKeys = shown && !Carrying;
        Viewport.LookAlways = CameraSettings.LookAlways && bridge is { InWorld: true };
        stripOverlay.IsWanted = shown && selectionName is not null;
        FitSideTabs();
    }

    private void FitSideTabs()
    {
        double room = Viewport.Bounds.Height - Hikari.Theme.ToolStripInset;
        if (BrowserOverlay.IsWanted)
            room -= browserTab.Height;
        if (stripOverlay.IsWanted)
            room -= Strip.Bounds.Height + Hikari.Theme.ToolStripInset;
        // The tools are in the middle of the left edge, which the Maps tab is at the top of.
        Toolbar.Tools.Measure(Size.Infinity);
        double above = (Viewport.Bounds.Height - Toolbar.Tools.DesiredSize.Height) / 2 - Hikari.Theme.ToolStripInset;
        mapsTab.FitHeight(toolsOverlay.IsWanted ? Math.Min(room, above) : room);
        propertiesTab.FitHeight(room);
    }

    /// <summary>Whether the world's game lists its objects.</summary>
    private bool HasObjects => streamed is { Objects.Count: > 0 };

    // The strip's values as the picked placement now stands, and what the toolbar can do.
    private void ShowValues()
    {
        Rendering.WorldPick? picked = Viewport.Renderer?.WorldPicked;
        if (picked is not null && selectionName is not null)
            Strip.Show(selectionName, Middle, Picks.Count > 1);
        Toolbar.Place.IsEnabled = picked is not null;
        Toolbar.ShowMoving(Moving);
        ShowProperties();
    }

    // Where the picked placement stands, or the middle of several (TransformGizmos.Middle).
    private Matrix4x4 Middle => Rendering.TransformGizmos.Middle([.. Picks.Select(pick => pick.Transform)]);

    /// <summary>Whether a gizmo is over the picked placement: the toolbar shown, a tool other than Select in hand.</summary>
    private bool GizmoOn => !Carrying && WorldToolSettings.Toolbar && WorldToolSettings.Tool != WorldTool.Select && bridge is { InWorld: true }
        && Viewport.Renderer?.WorldPicked is not null;

    /// <summary>The tool's gizmo over what's picked as it stands now, for the camera as it is.</summary>
    private Rendering.ITransformGizmo? Gizmo()
    {
        if (!GizmoOn || Viewport.Renderer is not { } renderer)
            return null;
        return Rendering.TransformGizmos.For(WorldToolSettings.Tool, Middle, WorldToolSettings.Local, renderer.Camera, Viewport.SurfaceSize.Height);
    }

    /// <summary>A left press on the view: a gizmo handle under it takes it, to drag the placement; else it's the camera's.</summary>
    private bool PressGizmo(int x, int y)
    {
        Properties.FinishTyping();
        if (Gizmo() is not { } gizmo || Viewport.Renderer is not { } renderer)
            return false;
        (int width, int height) = Viewport.SurfaceSize;
        Rendering.GizmoHandle handle = gizmo.HandleAt(renderer.Camera, width, height, new Vector2(x, y));
        if (handle == Rendering.GizmoHandle.None || gizmo.Press(handle, renderer.Camera, width, height, new Vector2(x, y)) is not { } press)
            return false;
        taken = handle;
        takenGizmo = gizmo;
        takenPress = press;
        takenStep = WorldToolSettings.SnapStep(WorldToolSettings.Tool);
        takenTransform = Middle;
        TakePicks(renderer);
        dragPointer = null;
        return true;
    }

    /// <summary>The drag ends: the change it made is kept, to undo.</summary>
    private void ReleaseGizmo()
    {
        Properties.FinishTyping();
        if (taken == Rendering.GizmoHandle.None)
            return;
        taken = Rendering.GizmoHandle.None;
        KeepMoves();
    }

    // What's picked is about to be moved: where each stands, and the move it had.
    private void TakePicks(Rendering.ViewportRenderer renderer) => takenPicks = PicksToMove(renderer);

    private (Rendering.WorldPick Pick, Matrix4x4? Move)[] PicksToMove(Rendering.ViewportRenderer renderer) =>
        [.. Picks.Select(pick => (pick, renderer.WorldMoves.TryGetValue((pick.Node.Id, pick.Instance), out Matrix4x4 moved) ? moved : (Matrix4x4?)null))];

    // Where what was taken stands now is kept, to undo as one.
    private void KeepMoves()
    {
        var dragged = takenPicks;
        takenPicks = [];
        KeepMoves(dragged);
    }

    private void KeepMoves((Rendering.WorldPick Pick, Matrix4x4? Move)[] dragged)
    {
        if (Viewport.Renderer is not { } renderer)
            return;
        List<Rendering.WorldEdit> made = [];
        if (maps is null)
            Keep();
        else
            maps.Together(Keep);
        edits.Add(made);
        ShowValues();

        void Keep()
        {
            foreach (var (pick, before) in dragged)
            {
                if (!renderer.WorldMoves.TryGetValue((pick.Node.Id, pick.Instance), out Matrix4x4 now) || now == pick.Transform)
                    continue;
                // One of the game's is changed in its map, opened for it.
                PlacedObject? own = OwnOf(pick);
                if (own is { Item.FixedSize: true })
                {
                    now = own.Allowed(now);
                    renderer.MoveWorldPlacement(pick.Node, pick.Instance, now);
                }
                made.Add(new Rendering.WorldEdit(pick.Node, pick.Instance, own?.Transform ?? before, now) { Own = own?.Map is { } map ? (map, own, -1) : null });
                if (own is not null)
                    maps!.Move(own, now);
            }
        }
    }

    /// <summary>
    /// Before each frame: the drag under way moves, turns or scales the placement as the pointer now is on its handle (in
    /// the tool's steps with snap on), the handle under the pointer lights, and the gizmo is drawn over the placement. Done
    /// here rather than in the window's messages, which a frame's waits can let through while it draws.
    /// </summary>
    private void DrawGizmo(Rendering.ViewportRenderer renderer)
    {
        (int width, int height) = Viewport.SurfaceSize;
        if (taken != Rendering.GizmoHandle.None && dragPointer is { } pointer && takenPicks.Length > 0)
        {
            dragPointer = null;
            if (takenGizmo?.Drag(takenPress, takenTransform, renderer.Camera, width, height, new Vector2(pointer.X, pointer.Y), takenStep) is { } dragged)
            {
                DragTo(dragged, takenGizmo is Rendering.ScaleGizmo, renderer);
                ShowValues();
            }
        }
        Rendering.ITransformGizmo? gizmo = Gizmo();
        MapBox? around = !Carrying && Picks.Count == 0 && MapsPanel is { IsVisible: true, PickedPart: { Map: { Hidden: false } within, Part: var part } } ? within.BoxOf(part) : null;
        if (gizmo is not null || connectors.Shown || around is not null)
        {
            List<Rendering.ViewportVertex> solid = [], seeThrough = [];
            if (gizmo is { } shown)
            {
                if (taken == Rendering.GizmoHandle.None && hoverPointer is { } over)
                    hovered = shown.HandleAt(renderer.Camera, width, height, new Vector2(over.X, over.Y));
                shown.Triangles(solid, seeThrough, renderer.Camera, taken != Rendering.GizmoHandle.None ? taken : hovered);
            }
            else if (around is { } box)
                Rendering.BoxEdges.Triangles(solid, box, renderer.Camera, height, Rendering.GizmoShapes.Flat(PickedInk));
            else
                connectors.Triangles(solid, renderer.Camera, height);
            if (!gizmoShown || solid.Count + seeThrough.Count != gizmoTriangles.Length || !solid.Concat(seeThrough).SequenceEqual(gizmoTriangles))
            {
                gizmoTriangles = [.. solid, .. seeThrough];
                renderer.ShowGizmo(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(solid), System.Runtime.InteropServices.CollectionsMarshal.AsSpan(seeThrough));
            }
            gizmoShown = true;
        }
        else if (gizmoShown)
        {
            renderer.ShowGizmo([], []);
            gizmoTriangles = [];
            gizmoShown = false;
            hovered = Rendering.GizmoHandle.None;
        }
    }

    // The colour of what's selected.
    private static readonly uint PickedInk = Rendering.ViewportMesh.Pack(Hikari.Theme.Selection.Color.R, Hikari.Theme.Selection.Color.G, Hikari.Theme.Selection.Color.B);

    // What's dragged goes with what the gizmo stood over: one placement to where that is, several round their middle.
    private void DragTo(Matrix4x4 to, bool scales, Rendering.ViewportRenderer renderer) =>
        renderer.MoveWorldPlacements([.. takenPicks.Select(taking =>
        {
            Rendering.WorldPick pick = taking.Pick;
            Matrix4x4 at = takenPicks.Length == 1 ? to : Rendering.TransformGizmos.With(pick.Transform, takenTransform, to, scales);
            return (pick.Node, pick.Instance, (Matrix4x4?)(maps?.Find(pick.Node)?.Allowed(at) ?? at));
        })]);

    /// <summary>Whether there's a change to take back, or something following the pointer to send back.</summary>
    internal bool CanUndo => Moving || edits.CanUndo;

    /// <summary>Whether there's a change undone to make again.</summary>
    internal bool CanRedo => !Moving && edits.CanRedo;

    /// <summary>Takes back the last change: what it moved goes where it stood before.</summary>
    internal void Undo()
    {
        Properties.FinishTyping();
        // Not put down yet, it only goes back.
        if (Moving)
        {
            StopMoving();
            return;
        }
        if (taken == Rendering.GizmoHandle.None && takenPicks.Length == 0 && edits.Undo() is { } made)
            Apply(made, back: true);
    }

    /// <summary>Makes the last change undone again.</summary>
    internal void Redo()
    {
        Properties.FinishTyping();
        // Not put down yet, it only goes back.
        if (Moving)
        {
            StopMoving();
            return;
        }
        if (taken == Rendering.GizmoHandle.None && takenPicks.Length == 0 && edits.Redo() is { } made)
            Apply(made, back: false);
    }

    /// <summary>
    /// Puts the camera where it sees all that's picked, from the way it looks now: back along its view from the middle of
    /// its bounds, far enough for them to fill about half the view.
    /// </summary>
    private void FrameSelection()
    {
        if (Picks.Count == 0)
        {
            FrameMap();
            return;
        }
        (Vector3 Center, float Radius)[] spheres = [.. Picks.Select(SphereOf)];
        Vector3 least = spheres[0].Center, most = least;
        foreach (var (at, reach) in spheres)
            (least, most) = (Vector3.Min(least, at - new Vector3(reach)), Vector3.Max(most, at + new Vector3(reach)));
        Vector3 center = (least + most) / 2;
        Frame(center, spheres.Max(sphere => Vector3.Distance(sphere.Center, center) + sphere.Radius));
    }

    // Goes to a sphere, looking the way the camera does, with so many times its size in the view.
    private void Frame(Vector3 center, float radius, float room = 2)
    {
        if (Viewport.Renderer is not { Camera: { } camera })
            return;
        float distance = Math.Max(radius, 0.5f) / camera.TanHalf * room;
        Viewport.Place(center - camera.Forward * distance, camera.Yaw, camera.Pitch);
    }

    // A placement's bounding sphere where it stands now, wherever its map has it.
    private static (Vector3 Center, float Radius) SphereOf(Rendering.WorldPick picked)
    {
        (Vector3 center, float radius) = picked.Instance >= 0 && picked.Node.Instances is { } instances && picked.Instance < instances.Count
            ? (instances[picked.Instance].Center, instances[picked.Instance].Radius)
            : (picked.Node.Center, picked.Node.Radius);
        Matrix4x4 original = picked.Instance >= 0 ? picked.Node.Instances[picked.Instance].Transform : picked.Node.Transform;
        if (Matrix4x4.Invert(original, out Matrix4x4 back))
            center = Vector3.Transform(Vector3.Transform(center, back), picked.Transform);
        return (center, radius);
    }

    private void OnCoversChanged(object? sender, TopLevel window)
    {
        if (window == top)
            Refresh();
    }

    private void OnMenusChanged(object? sender, EventArgs e) => Refresh();

    /// <summary>Puts the camera at the tab's spot: where it was left, or the game's landmark.</summary>
    private void Place()
    {
        if (bridge is not { HasWorld: true } model)
            return;
        WorldSpot spot = model.WorldSpot;
        Viewport.Frame(new CommonFury.Numerics.Aabb3(spot.Eye - new Vector3(Reach), spot.Eye + new Vector3(Reach)));
        Viewport.Place(spot.Eye, spot.Yaw, spot.Pitch);
        Viewport.FreeSpeed = flySpeed;
    }

    // Tells the tab where the camera is, and what's streamed, while the world is shown.
    private void Follow()
    {
        // Once the wheel rests, not at each step.
        if (speedChanged)
        {
            speedChanged = false;
            CameraSettings.Speed = flySpeed;
        }
        if (bridge is { InWorld: true } model && Viewport.CameraSpot is { } camera)
        {
            model.RememberWorldSpot(new WorldSpot(camera.Eye, camera.Yaw, camera.Pitch));
            if (streamer is { Status.Length: > 0 } streaming)
                model.SetWorldStatus(streaming.Status);
        }
    }

    /// <summary>
    /// Streams the world whose index this is, or none: what another world streamed goes. Tabs of the same game share
    /// one index, and what it streamed.
    /// </summary>
    private void Stream(WorldIndex? index)
    {
        if (ReferenceEquals(index, streamed))
            return;
        streamer?.Dispose();
        streamer = null;
        streamed = index;
        Viewport.Renderer?.ClearWorld();
        Shelf.Game = bridge is { } tab ? GameCatalog.Edition(tab.GameEditionId)?.Game.Id ?? "" : "";
        Shelf.World = index;
        // What was moved went with the world.
        edits.Clear();
        taken = Rendering.GizmoHandle.None;
        takenPicks = [];
        grabbed = [];
        // What it may keep sized by the GPU's memory budget now: a smaller GPU keeps less than the 4 GB a large one does.
        if (index is not null)
            ShowMapGroups(index);
        if (index is not null)
            streamer = new WorldStreamer(index, WorldStreamer.ResidenceFor(Rendering.GpuDevice.Made?.Adapter.LocalMemoryBudget() ?? 0)) { Weather = bridge?.WorldWeather };
        ShowMapsOf(index is null ? null : bridge?.Maps);
    }

    /// <summary>Whether something the main window draws covers the viewport now: a dialog, a menu, the loading cover.</summary>
    internal bool Covered => aside || top is not null && (ModalOverlay.IsDrawnIn(top) || Hikari.RetroMenu.AnyOpenOver(top)) || bridge?.GameLoading == true;

    private bool aside;

    /// <summary>A file's page is shown in place of the tab's: the world waits as it is, its view and its tools hidden.</summary>
    internal void SetAside(bool value)
    {
        if (aside == value)
            return;
        aside = value;
        Refresh();
    }

    private void Refresh()
    {
        if (top is not null)
            bridge?.ResumeWorld();
        Stream(top is null ? null : bridge?.WorldIndex);
        // The loading screen while the index is made: the stage, small and capitalised, and how far, when known. Then
        // while the shaders compile, if they still are.
        bool compiling = shaders is { IsCompleted: false };
        bool preparing = bridge is { InWorld: true } && (bridge.WorldPreparing || compiling && bridge.WorldFailure is null);
        Cover.IsVisible = preparing || viewFailure is not null && bridge is { InWorld: true };
        Pattern.IsRunning = Loading.IsRunning = preparing;
        if (viewFailure is not null && !preparing)
        {
            // The 3D view stopped: why, in place of a frozen frame.
            Loading.Title = "THE 3D VIEW STOPPED";
            Loading.Detail = viewFailure;
            Loading.Progress = null;
            Loading.ProgressText = null;
        }
        else if (bridge?.WorldFailure is { } failure)
        {
            // Why it couldn't be made, the train standing still.
            Loading.Title = "COULDN'T PREPARE THE WORLD";
            Loading.Detail = failure;
            Loading.Progress = null;
            Pattern.IsRunning = Loading.IsRunning = false;
        }
        else if (bridge is { WorldPreparing: false } && compiling)
        {
            Loading.Title = "COMPILING SHADERS";
            Loading.Detail = "Preparing the world";
            Loading.Progress = null;
            Loading.ProgressText = null;
        }
        else if (bridge is not null)
        {
            Loading.Title = bridge.WorldStage.ToUpperInvariant();
            Loading.Detail = "Preparing the world";
            Loading.Progress = bridge.WorldProgress;
            Loading.ProgressText = bridge.WorldProgress is { } share
                ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{share * 100:0}%") : null;
        }
        bool shown = bridge is { InWorld: true, WorldReady: true } && !compiling && !Covered;
        ShowTools();
        int request = ++shownRequest;
        if (!shown)
        {
            Viewport.ReleaseLook();
            Viewport.IsVisible = false;
            follow.Stop();
        }
        else if (!Viewport.IsVisible)
        {
            // Back once the cover has gone, unless something covered it again meanwhile.
            DispatcherTimer.RunOnce(() =>
            {
                if (request != shownRequest)
                    return;
                Viewport.IsVisible = true;
                follow.Start();
                Dispatcher.UIThread.Post(Viewport.FocusViewport, DispatcherPriority.Input);
            }, SettleTime);
        }
        else
        {
            follow.Start();
        }
    }
}
