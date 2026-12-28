using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia;
using Avalonia.Input;
using Avalonia.VisualTree;
using System.Numerics;
using System.Runtime.CompilerServices;
using HikariHopper.Core;
using HikariHopper.Rendering.World;
using HikariHopper.ViewModels;
using HikariHopper.Views;
using HikariHopper.Views.Controls;
using HikariHopper.Games.Gta5;
using HikariHopper.Games.Rdr2;

namespace HikariHopper.Tests;

/// <summary>A game's tab has two sides, Files and World: for RDR2, whose world HikariHopper shows.</summary>
[Collection(ExplorerCollection.Name)]
public sealed class WorldFaceTests : ExplorerTestBase
{
    // A folder taken for an RDR2 installation, with a file and a folder of its own.
    private string MakeRdr2()
    {
        string root = MakeGame("Red Dead Redemption 2", "RDR2.exe");
        Directory.CreateDirectory(Path.Combine(root, "x64"));
        Write(Path.Combine(root, "notes.txt"), "rdr2");
        LoadHook = path => new LoadedGame(Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar), Rdr2Game.Edition, Rdr2Keys.Bundled);
        return root;
    }

    [AvaloniaFact]
    public void An_archive_looked_into_can_be_renamed_and_replaced()
    {
        string root = MakeRdr2(), path = Path.Combine(root, "mod.rpf");
        void Save(string to, string text) =>
            Rpf8Writer.Instance.FromFolder("mod.rpf", Path.GetDirectoryName(Write(Path.Combine(Work, text, "readme.txt"), text))!).Save(to);
        Save(path, "before");
        var tab = new ExplorerViewModel();
        tab.OpenGame(root);
        Settle([tab]);
        tab.ActivateEntry(RowFor(tab, "mod.rpf"));
        Assert.Equal(["readme.txt"], ListedNames(tab));
        tab.ShowGame();

        var folder = new EntryCreationTarget(Directory: root);
        Assert.Equal("renamed.rpf", EntryOperations.RenameAt(folder, "mod.rpf", "renamed.rpf"));

        // Another in its place while the first is still open.
        string other = Path.Combine(Work, "other", "renamed.rpf");
        Directory.CreateDirectory(Path.GetDirectoryName(other)!);
        Save(other, "after");
        EntryOperations.ImportAt(folder, [other], ImportConflict.Replace);
        Assert.False(File.Exists(path));
        using (var now = RedFury.Rpf.RpfArchive.Open(Path.Combine(root, "renamed.rpf")))
            Assert.Equal("after", System.Text.Encoding.UTF8.GetString(now.Entries[0].Read()));
        tab.CloseWorkspace();
    }

    private ExplorerViewModel OpenRdr2()
    {
        var tab = new ExplorerViewModel();
        tab.OpenGame(MakeRdr2());
        Settle([tab]);
        Assert.True(tab.HasGame);
        return tab;
    }

    [Fact]
    public void Each_game_has_a_World_side_that_starts_at_its_own_landmark()
    {
        var gta = new ExplorerViewModel();
        gta.OpenGame(MakeGame());
        Settle([gta]);
        Assert.True(gta.HasWorld);
        Assert.Equal("Legion Square", gta.WorldLandmark!.Name);
        gta.ShowWorld();
        Assert.True(gta.InWorld);

        ExplorerViewModel rdr2 = OpenRdr2();
        Assert.True(rdr2.HasWorld);
        Assert.Equal("Valentine", rdr2.WorldLandmark!.Name);
    }

    [Fact]
    public void The_World_side_starts_at_the_landmark_and_Back_and_Forward_go_through_both_sides()
    {
        ExplorerViewModel tab = OpenRdr2();
        tab.Navigate("x64");
        tab.ShowWorld();
        Assert.True(tab.InWorld);
        Assert.Equal("World", tab.TabTitle);
        Assert.False(tab.CanGoUp);
        WorldLandmark landmark = tab.WorldLandmark!;
        Assert.Equal(new WorldSpot(landmark.Eye, landmark.Yaw, landmark.Pitch).Coordinates, tab.WorldCoordinates);

        // The camera moves; Back is the files where they were left, Forward the world where the camera was.
        var moved = new WorldSpot(new System.Numerics.Vector3(-250, 800, 140), 1, .3f);
        tab.RememberWorldSpot(moved);
        Assert.Equal("-250.00, 800.00, 140.00", tab.WorldCoordinates);
        tab.GoBack();
        Assert.False(tab.InWorld);
        Assert.Equal("x64", tab.CurrentPath);
        Assert.Equal("x64", tab.TabTitle);
        int requests = 0;
        tab.WorldSpotRequested += (_, _) => requests++;
        tab.GoForward();
        Assert.True(tab.InWorld);
        Assert.Equal(moved, tab.WorldSpot);
        Assert.Equal(1, requests);

        // A folder asked for from the world is the files again, one more stop: Back is the world.
        tab.Navigate(".");
        Assert.False(tab.InWorld);
        Assert.Equal(".", tab.CurrentPath);
        tab.GoBack();
        Assert.True(tab.InWorld);
    }

    [Fact]
    public void The_world_opens_where_it_was_left_in_that_installation_until_the_game_closes()
    {
        ExplorerViewModel first = OpenRdr2();
        first.ShowWorld();
        var left = new WorldSpot(new System.Numerics.Vector3(-1200, 300, 60), -2, .1f);
        first.RememberWorldSpot(left);
        first.ShowFiles();

        // Another tab of the same installation starts there.
        var second = new ExplorerViewModel();
        second.OpenGame(first.GamePath);
        Settle([second]);
        Assert.Equal(left, second.WorldSpot);

        // Closing the game leaves the world for the files.
        second.ShowWorld();
        second.CloseWorkspace();
        Assert.False(second.InWorld);
        Assert.False(second.HasWorld);
    }

    // The explorer window with an RDR2 game open.
    private (MainWindow Window, ExplorerSession Session) OpenWindow()
    {
        string root = MakeRdr2();
        var session = new ExplorerSession();
        var window = new MainWindow { Width = 1360, Height = 840 };
        session.Attach(window);
        window.Show();
        session.Tabs.ActiveBridge.OpenGame(root);
        Settle(session.Tabs);
        TestWait.Pump(100);
        return (window, session);
    }

    private static T Find<T>(Window window) where T : Avalonia.Visual => window.GetVisualDescendants().OfType<T>().First();

    [AvaloniaFact]
    public void The_status_bar_switch_and_F6_flip_the_tab_between_its_files_and_its_world()
    {
        var (window, session) = OpenWindow();
        ExplorerViewModel tab = session.Tabs.ActiveBridge;
        StatusBar status = Find<StatusBar>(window);
        NavigationBar navigation = Find<NavigationBar>(window);
        WorkspaceView workspace = Find<WorkspaceView>(window);
        Assert.True(status.FaceSwitch.IsVisible);
        Assert.Equal(0, status.FaceSwitch.SelectedIndex);
        Assert.True(navigation.AddressBar.IsVisible);
        Assert.False(navigation.CoordinatesBar.IsVisible);

        // The globe: the world in the files' place, its address in the path's.
        status.FaceSwitch.Pick(1);
        TestWait.Pump(100);
        Assert.True(tab.InWorld);
        Assert.Equal(1, status.FaceSwitch.SelectedIndex);
        Assert.NotNull(workspace.World);
        Assert.True(workspace.WorldHost.IsVisible);
        Assert.False(workspace.Split.IsVisible);
        Assert.False(navigation.UpButton.IsVisible);
        Assert.False(navigation.AddressBar.IsVisible);
        Assert.False(navigation.SearchBox.IsVisible);
        Assert.False(navigation.ViewModeSlot.IsVisible);
        Assert.True(navigation.CoordinatesBar.IsVisible);
        // The time of day at the status bar's end, as the model viewer's footer has it.
        Assert.True(status.TimeWell.IsVisible);
        Assert.Equal(tab.WorldCoordinates, navigation.CoordinatesText.Text);
        Assert.True(status.WorldText.IsVisible);
        Assert.False(status.ItemCountText.IsVisible);

        // F6 back to the files, as they were.
        window.KeyPressQwerty(PhysicalKey.F6, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.F6, RawInputModifiers.None);
        TestWait.Pump(100);
        Assert.False(tab.InWorld);
        Assert.True(workspace.Split.IsVisible);
        Assert.False(workspace.WorldHost.IsVisible);
        Assert.True(navigation.UpButton.IsVisible);
        Assert.True(navigation.AddressBar.IsVisible);
        Assert.True(navigation.SearchBox.IsVisible);
        Assert.False(navigation.CoordinatesBar.IsVisible);
        Assert.False(status.TimeWell.IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void The_magnet_dropdown_edits_steps_and_can_place_on_surfaces_with_snapping_off()
    {
        var toolbar = new WorldToolbar();
        var window = new Window { Content = toolbar, SizeToContent = SizeToContent.WidthAndHeight };
        window.Show();
        toolbar.OptionsButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        TestWait.Pump(60);
        DropdownWindow dropdown = Assert.IsType<DropdownWindow>(toolbar.OptionsWindow);
        Assert.True(toolbar.OptionsButton.Sunken);
        ScrubField[] fields = dropdown.GetVisualDescendants().OfType<ScrubField>().ToArray();
        Assert.Equal([.5f, 15, .1f, 0], fields.Select(f => f.Value));
        Assert.False(fields[3].IsEffectivelyEnabled);
        var placement = dropdown.GetVisualDescendants().OfType<SegmentedSwitch>().Single(s => s.Sides[0].Text == "Pivot");
        placement.Pick(1);
        Assert.True(fields[3].IsEffectivelyEnabled);
        Assert.Equal(WorldPlacementMode.Surface, WorldToolSettings.Placement);
        placement.Pick(2);
        Assert.Equal(WorldPlacementMode.Connector, WorldToolSettings.Placement);
        Assert.False(fields[3].IsEffectivelyEnabled);
        var repeat = dropdown.GetVisualDescendants().OfType<OnOffSwitch>().Last();
        repeat.IsOn = true;
        Assert.True(WorldToolSettings.KeepPlacing);
        placement.Pick(1);
        Assert.False(WorldToolSettings.Snap);
        static void Type(ScrubField field, string text)
        {
            field.StartTyping();
            field.Editor!.Text = text;
            field.FinishTyping(true);
        }
        Type(fields[0], "0");
        Assert.Equal(.001f, fields[0].Value);
        Type(fields[0], "0,125");
        Type(fields[1], "22.5");
        Type(fields[2], "0.25");
        Find<OnOffSwitch>(dropdown).IsOn = true;
        Assert.True(toolbar.SnapButton.Sunken);
        Assert.Equal(.125f, WorldToolSettings.SnapStep(WorldTool.Move));
        Assert.Equal(22.5f, WorldToolSettings.SnapStep(WorldTool.Rotate));
        Assert.Equal(.25f, WorldToolSettings.SnapStep(WorldTool.Scale));
        var strip = new WorldValuesStrip();
        WorldToolSettings.Tool = WorldTool.Rotate;
        strip.Show("roof", Matrix4x4.Identity);
        Assert.Contains("snap 22.5°", strip.Text);
        fields[3].StartTyping();
        fields[3].Editor!.Text = "-0.03";
        window.Hide();
        Assert.Equal(-.03f, WorldToolSettings.SurfaceOffset.Value);
        Assert.Null(toolbar.OptionsWindow);
        Assert.False(toolbar.OptionsButton.Sunken);
        window.Close();
    }

    [AvaloniaFact]
    public void The_orientation_is_switched_by_its_button_or_chosen_from_its_list()
    {
        var toolbar = new WorldToolbar();
        var window = new Window { Content = toolbar, SizeToContent = SizeToContent.WidthAndHeight };
        window.Show();
        TestWait.Pump(60);
        WorldToolSettings.Local = false;
        toolbar.SpaceButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.True(WorldToolSettings.Local);
        toolbar.SpaceOptionsButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        TestWait.Pump(60);
        DropdownWindow dropdown = Assert.IsType<DropdownWindow>(toolbar.SpaceOptionsWindow);
        Assert.True(toolbar.SpaceOptionsButton.Sunken);
        ChoiceRow[] rows = [.. dropdown.GetVisualDescendants().OfType<ChoiceRow>()];
        Assert.Equal([("World", false), ("Local", true)], rows.Select(row => (row.Text, row.Chosen)));
        // Just under its button, their left edges together.
        PixelPoint button = toolbar.SpaceButton.PointToScreen(new Point(0, toolbar.SpaceButton.Bounds.Height));
        Assert.Equal(new PixelPoint(button.X, button.Y + 3), Find<ChoiceFrame>(dropdown).PointToScreen(default));
        rows[0].Trigger();
        TestWait.Pump(60);
        Assert.False(WorldToolSettings.Local);
        Assert.Null(toolbar.SpaceOptionsWindow);
        Assert.False(toolbar.SpaceOptionsButton.Sunken);
        window.Close();
    }

    [AvaloniaFact]
    public void The_camera_dropdown_sets_how_the_mouse_looks_and_the_speed()
    {
        var toolbar = new WorldToolbar();
        var window = new Window { Content = toolbar.Camera, SizeToContent = SizeToContent.WidthAndHeight };
        var other = new Window { Content = toolbar, SizeToContent = SizeToContent.WidthAndHeight };
        other.Show();
        window.Show();
        float told = 0;
        toolbar.SpeedEdited += value => told = value;
        void Open()
        {
            toolbar.CameraOptionsButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            TestWait.Pump(60);
        }
        Open();
        DropdownWindow dropdown = Assert.IsType<DropdownWindow>(toolbar.CameraOptionsWindow);
        Assert.True(toolbar.CameraOptionsButton.Sunken);
        ScrubField speed = Find<ScrubField>(dropdown);
        Assert.Equal("30 m/s", speed.Text);
        // How the mouse looks is the free camera's.
        Assert.False(Find<SegmentedSwitch>(dropdown).IsEffectivelyEnabled);
        // Each part of the slider multiplies: a third of it is ten times.
        speed.BeginDrag();
        speed.Drag((float)speed.Bounds.Width / 3, fine: false, continuing: false);
        Assert.Equal(300, told, 1f);
        speed.BeginDrag();
        speed.Drag(-1000, fine: false, continuing: false);
        Assert.Equal(1, told);
        toolbar.ShowSpeed(52);
        Assert.Equal("52 m/s", speed.Text);
        // Another of the toolbar's buttons closes it; it opens as things now are.
        toolbar.FreeButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        TestWait.Pump(500);
        Assert.Null(toolbar.CameraOptionsWindow);
        Assert.True(WorldToolSettings.FreeCamera);
        Open();
        var look = Find<SegmentedSwitch>(toolbar.CameraOptionsWindow!);
        Assert.True(look.IsEffectivelyEnabled);
        Assert.Equal("52 m/s", Find<ScrubField>(toolbar.CameraOptionsWindow!).Text);
        look.Pick(1);
        Assert.True(WorldToolSettings.LookAlways);
        look.Pick(0);
        Assert.False(WorldToolSettings.LookAlways);
        WorldToolSettings.FreeCamera = false;
        window.Close();
        other.Close();
    }

    [AvaloniaFact]
    public void The_toolbar_shows_over_the_world_from_the_status_bar_or_T()
    {
        var (window, session) = OpenWindow();
        ExplorerViewModel tab = session.Tabs.ActiveBridge;
        StatusBar status = Find<StatusBar>(window);
        // The world is prepared once asked for (#415), not as the game opens.
        tab.EnsureWorld();
        TestWait.Until(() => tab.WorldReady || tab.WorldFailure is not null, "the world's index");
        // Its switch is on the World side only, after its sides.
        Assert.False(status.ToolbarWell.IsVisible);
        tab.ShowWorld();
        TestWait.Pump(WorldView.SettleTime.Milliseconds + 100);
        WorldView world = Find<WorkspaceView>(window).World!;
        Assert.True(status.ToolbarWell.IsVisible);
        Assert.False(WorldToolSettings.Toolbar);
        Assert.False(world.ToolbarOverlay.IsWanted);

        // The status bar's switch shows it over the view's top, for every tab.
        status.ToolbarButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        TestWait.Pump(50);
        Assert.True(WorldToolSettings.Toolbar);
        Assert.True(status.ToolbarButton.Raised);
        Assert.True(world.ToolbarOverlay.IsWanted);
        // Its tools go down the view's left, in the middle of its height.
        Assert.True(world.ToolsOverlay.IsShown);
        PixelPoint corner = world.Viewport.PointToScreen(default);
        PixelPoint column = world.ToolsOverlay.Window!.Position;
        Assert.Equal(corner.X + Ui.Theme.ToolStripInset, column.X);
        Assert.Equal(corner.Y + (world.Viewport.Bounds.Height - world.Toolbar.Tools.Bounds.Height) / 2, column.Y, 1.0);
        Assert.True(world.Toolbar.Tools.Bounds.Height > world.Toolbar.Tools.Bounds.Width);
        // Nothing picked: no strip, nothing to move, nothing to undo.
        Assert.False(world.Toolbar.Place.IsEnabled);
        Assert.False(world.StripOverlay.IsWanted);
        Assert.False(world.CanUndo);

        // 1 to 4 take a tool, which the toolbar shows pressed in; T hides it, and the keys are the camera's again.
        world.Shortcut('3');
        Assert.Equal(WorldTool.Rotate, WorldToolSettings.Tool);
        Assert.True(world.Toolbar.ToolButton(WorldTool.Rotate).Sunken);
        Assert.False(world.Toolbar.ToolButton(WorldTool.Select).Sunken);
        world.Toolbar.SnapButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Assert.True(WorldToolSettings.Snap);
        Assert.True(world.Toolbar.SnapButton.Sunken);
        // Blender's keys do too, and the letters that fly are the tools' while they're shown.
        foreach (var (key, tool) in new[] { ('G', WorldTool.Move), ('S', WorldTool.Scale), ('W', WorldTool.Select), ('R', WorldTool.Rotate) })
        {
            world.Shortcut(key);
            Assert.Equal(tool, WorldToolSettings.Tool);
        }
        Assert.True(world.Viewport.ToolKeys);
        // The camera's buttons are at the top right. Free, by its button or V, the letters fly it with the tools shown, so
        // the tools they'd take are left as they are; the others still take theirs.
        PixelPoint right = world.CameraOverlay.Window!.Position;
        Assert.True(world.CameraOverlay.IsShown);
        Assert.Equal(corner.Y + Ui.Theme.ToolStripInset, right.Y);
        Assert.True(right.X > corner.X + world.Viewport.Bounds.Width / 2 + 100);
        Assert.False(world.Toolbar.FreeButton.Sunken);
        world.Toolbar.FreeButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.True(WorldToolSettings.FreeCamera);
        Assert.True(world.Toolbar.FreeButton.Sunken);
        Assert.False(world.Viewport.ToolKeys);
        Assert.False(world.Viewport.LookAlways);
        world.Shortcut('S');
        world.Shortcut('W');
        Assert.Equal(WorldTool.Rotate, WorldToolSettings.Tool);
        world.Shortcut('G');
        Assert.Equal(WorldTool.Move, WorldToolSettings.Tool);
        world.Shortcut('R');
        WorldToolSettings.LookAlways = true;
        Assert.True(world.Viewport.LookAlways);
        world.Shortcut('V');
        Assert.False(WorldToolSettings.FreeCamera);
        Assert.False(world.Viewport.LookAlways);
        Assert.True(world.Viewport.ToolKeys);
        WorldToolSettings.LookAlways = false;
        world.Shortcut('T');
        TestWait.Pump(50);
        Assert.False(world.CameraOverlay.IsWanted);
        Assert.False(world.Viewport.ToolKeys);
        Assert.False(WorldToolSettings.Toolbar);
        Assert.False(world.ToolbarOverlay.IsWanted);
        Assert.False(status.ToolbarButton.Raised);
        world.Shortcut('2');
        Assert.Equal(WorldTool.Rotate, WorldToolSettings.Tool);

        // On the files side it goes with the world.
        world.Shortcut('T');
        tab.ShowFiles();
        TestWait.Pump(50);
        Assert.False(world.ToolbarOverlay.IsShown);
        Assert.False(world.ToolsOverlay.IsShown);
        Assert.False(status.ToolbarWell.IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void Escape_clears_the_world_pick_without_reverting_the_placement()
    {
        // The headless host has no native window. Give it an offscreen renderer and send WM_KEYDOWN directly.
        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "renderer")]
        static extern ref Rendering.ViewportRenderer? Renderer(ViewportHost host);
        [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "Handle")]
        static extern nint? Handle(ViewportHost host, nint window, uint message, nuint key, nint data);

        var tab = OpenRdr2();
        tab.ShowWorld();
        var world = new WorldView { DataContext = tab };
        var gpu = Rendering.GpuDevice.Shared;
        lock (gpu.Gate)
        {
            using var renderer = new Rendering.ViewportRenderer(gpu);
            Renderer(world.Viewport) = renderer;
            var node = new WorldLodNode(new(1, 1), null, new(2, 1), Matrix4x4.Identity, Vector3.Zero, 1, 100, 0, 0);
            var moved = Matrix4x4.CreateTranslation(10, 0, 0);
            renderer.MoveWorldPlacement(node, -1, moved);
            renderer.PickWorld(new(node.Asset, node, -1, moved));
            Handle(world.Viewport, 0, 0x0100, 0x1B, 0);
            TestWait.Pump(30);
            Assert.Null(renderer.WorldPicked);
            Assert.False(world.Toolbar.Place.IsEnabled);
            Assert.Equal(moved, renderer.WorldMoves[(node.Id, -1)]);
            Assert.True(tab.InWorld);
        }
    }

    [AvaloniaFact]
    public void The_strip_names_what_is_selected_and_is_there_only_while_something_is()
    {
        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "renderer")]
        static extern ref Rendering.ViewportRenderer? Renderer(ViewportHost host);

        GameWorld.Builder = (root, _, _, _, _) => new LevelledWorld(root);
        var (window, session) = OpenWindow();
        ExplorerViewModel tab = session.Tabs.ActiveBridge;
        tab.ShowWorld();
        TestWait.Until(() => tab.WorldReady, "the world's index");
        TestWait.Pump(100);
        WorldView world = Find<WorkspaceView>(window).World!;
        WorldToolSettings.Toolbar = true;
        Assert.True(world.ToolbarOverlay.IsWanted);
        Assert.False(world.StripOverlay.IsWanted);

        var gpu = Rendering.GpuDevice.Shared;
        lock (gpu.Gate)
        {
            using var renderer = new Rendering.ViewportRenderer(gpu);
            Renderer(world.Viewport) = renderer;
            var node = new WorldLodNode(new(1, 1), null, new(2, 1), Matrix4x4.Identity, Vector3.Zero, 1, 100, 0, 0);
            renderer.PickWorld(new(node.Asset, node, -1, Matrix4x4.CreateTranslation(10, 0, 0)));
            WorldToolSettings.Tool = WorldTool.Move;
            Assert.True(world.StripOverlay.IsWanted);
            Assert.StartsWith("0x00000002   |   Position   X 10.00", world.Strip.Text);
            // It's the toolbar's: hidden with it.
            WorldToolSettings.Toolbar = false;
            Assert.False(world.StripOverlay.IsWanted);
            WorldToolSettings.Toolbar = true;
            Assert.True(world.StripOverlay.IsWanted);

            // Another level's world comes with nothing selected.
            WorldIndex shown = tab.WorldIndex!;
            tab.SetWorldLevel(tab.WorldLevels.Single(level => level.Folder == "mpbeach"));
            TestWait.Until(() => tab.WorldReady && tab.WorldIndex != shown, "the level's index");
            Assert.Null(renderer.WorldPicked);
            Assert.False(world.StripOverlay.IsWanted);
            Assert.False(world.Toolbar.Place.IsEnabled);
            Renderer(world.Viewport) = null;
        }
        window.Close();
    }

    [Fact]
    public void The_strip_shows_the_tools_values_axis_by_axis()
    {
        var strip = new WorldValuesStrip();
        System.Numerics.Matrix4x4 transform = System.Numerics.Matrix4x4.CreateScale(2, 2, 3) * System.Numerics.Matrix4x4.CreateRotationZ(MathF.PI / 2) * System.Numerics.Matrix4x4.CreateTranslation(195.42f, -1830.1f, 31.75f);
        var tool = WorldToolSettings.Tool;
        try
        {
            WorldToolSettings.Tool = WorldTool.Move;
            strip.Show("prop_ls_sculpture_01", transform);
            Assert.Equal("prop_ls_sculpture_01   |   Position   X 195.42   Y -1830.10   Z 31.75   World", strip.Text);
            WorldToolSettings.Tool = WorldTool.Rotate;
            strip.Show("prop_ls_sculpture_01", transform);
            Assert.Equal("prop_ls_sculpture_01   |   Rotation   X 0.0°   Y 0.0°   Z 90.0°   World", strip.Text);
            WorldToolSettings.Tool = WorldTool.Scale;
            strip.Show("prop_ls_sculpture_01", transform);
            Assert.Equal("prop_ls_sculpture_01   |   Scale   X 2.00   Y 2.00   Z 3.00   Local", strip.Text);
        }
        finally
        {
            WorldToolSettings.Tool = tool;
        }
    }

    [AvaloniaFact]
    public void The_time_of_day_is_the_tabs_and_the_title_bars_menus_open_over_the_world()
    {
        var (window, session) = OpenWindow();
        ExplorerViewModel tab = session.Tabs.ActiveBridge;
        tab.ShowWorld();
        TestWait.Pump(100);
        StatusBar status = Find<StatusBar>(window);
        status.Dial.Hours = 21;
        tab.SetWorldHours(21);
        TestWait.Pump(50);
        Assert.Equal(TimeDial.Clock(21), status.TimeButton.Text);
        Assert.Equal(21, status.TimeGlyph.Hours);
        WorldView world = Find<WorkspaceView>(window).World!;
        Assert.Equal(21, world.Viewport.Hours);

        // A title-bar menu over it opens as a window of its own, drawn over the viewport, which keeps drawing.
        MenuRow menus = Find<MenuRow>(window);
        HikariHopper.Views.Controls.RetroMenu view = menus.MenuFor(menus.ViewButton);
        menus.Toggle(menus.ViewButton);
        TestWait.Pump(50);
        Assert.NotNull(menus.OpenWindow);
        Assert.True(menus.ViewButton.MenuOpen);
        Assert.False(view.IsOpen);
        Assert.False(world.Covered);
        Assert.True(world.Viewport.IsVisible);
        // Pointing at another title opens its menu in the first's place.
        HikariHopper.Views.Controls.DropdownWindow first = menus.OpenWindow!;
        menus.Toggle(menus.GoButton);
        TestWait.Pump(50);
        Assert.False(first.IsVisible);
        Assert.False(menus.ViewButton.MenuOpen);
        Assert.True(menus.GoButton.MenuOpen);
        menus.Toggle(menus.GoButton);
        TestWait.Pump(50);
        Assert.Null(menus.OpenWindow);
        Assert.False(menus.GoButton.MenuOpen);

        // One of its items closes it, after doing what it does: Back, to the files.
        menus.Toggle(menus.GoButton);
        TestWait.Pump(50);
        HikariHopper.Views.Controls.RetroMenuItem back = menus.MenuFor(menus.GoButton).Items
            .OfType<HikariHopper.Views.Controls.RetroMenuItem>().Single(item => item.Text == "Back");
        back.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.MenuItem.ClickEvent));
        TestWait.Pump(200);
        Assert.Null(menus.OpenWindow);
        Assert.False(tab.InWorld);

        // The window's shortcuts still work while one is open, and close it: F6, to the files.
        tab.ShowWorld();
        TestWait.Pump(100);
        menus.Toggle(menus.ViewButton);
        TestWait.Pump(50);
        HikariHopper.Views.Controls.DropdownWindow open = menus.OpenWindow!;
        // The press closes it, so its release has nowhere to go.
        open.KeyPressQwerty(PhysicalKey.F6, RawInputModifiers.None);
        TestWait.Pump(200);
        Assert.False(tab.InWorld);
        Assert.Null(menus.OpenWindow);
        Assert.False(open.IsVisible);

        // On the files' side, the menu is drawn in the main window, as before.
        menus.Toggle(menus.ViewButton);
        TestWait.Pump(50);
        Assert.True(view.IsOpen);
        Assert.Null(menus.OpenWindow);
        menus.Toggle(menus.ViewButton);
        TestWait.Pump(50);
        Assert.False(view.IsOpen);
        window.Close();
    }

    // Clicks a title of the menu bar, or an item in a menu's window, with the pointer, as a person does.
    private static void Click(Window window, Avalonia.Controls.Control control)
    {
        Avalonia.Point at = control.TranslatePoint(new Avalonia.Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseMove(at);
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        TestWait.Pump(100);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_title_bar_menus_items_work_over_the_world_when_clicked(bool usedOnTheFilesFirst)
    {
        var (window, session) = OpenWindow();
        ExplorerViewModel tab = session.Tabs.ActiveBridge;
        tab.EnsureWorld();
        TestWait.Until(() => tab.WorldReady || tab.WorldFailure is not null, "the world's index");
        MenuRow menus = Find<MenuRow>(window);
        // Used on the files' side first: drawn in the main window, then closed.
        if (usedOnTheFilesFirst)
        {
            Click(window, menus.GoButton);
            Assert.True(menus.MenuFor(menus.GoButton).IsOpen);
            Click(window, menus.GoButton);
            Assert.False(menus.MenuFor(menus.GoButton).IsOpen);
        }
        tab.ShowWorld();
        TestWait.Pump(100);

        // Over the world: the title opens its menu as a window of its own, and a click on Back goes back to the files.
        Click(window, menus.GoButton);
        HikariHopper.Views.Controls.DropdownWindow open = Assert.IsType<HikariHopper.Views.Controls.DropdownWindow>(menus.OpenWindow);
        HikariHopper.Views.Controls.RetroMenuItem back = menus.MenuFor(menus.GoButton).Items
            .OfType<HikariHopper.Views.Controls.RetroMenuItem>().Single(item => item.Text == "Back");
        Assert.True(back.IsEffectivelyEnabled);
        Click(open, back);
        TestWait.Pump(200);
        Assert.False(tab.InWorld);
        Assert.Null(menus.OpenWindow);

        // Back on the files' side, the same menu is drawn in the main window again, and its items work there too: Forward,
        // to the world.
        Click(window, menus.GoButton);
        Assert.True(menus.MenuFor(menus.GoButton).IsOpen);
        HikariHopper.Views.Controls.RetroMenuItem forward = menus.MenuFor(menus.GoButton).Items
            .OfType<HikariHopper.Views.Controls.RetroMenuItem>().Single(item => item.Text == "Forward");
        Click(window, forward);
        TestWait.Pump(200);
        Assert.True(tab.InWorld);
        window.Close();
    }

    [AvaloniaFact]
    public void The_files_items_leave_the_Edit_menu_and_are_off_in_View_over_the_world_as_are_their_shortcuts()
    {
        // Which side the tab is on decides the items, not whether its world is prepared, which since #415 starts only
        // once the world is first shown.
        var (window, session) = OpenWindow();
        ExplorerViewModel tab = session.Tabs.ActiveBridge;
        MenuRow menus = Find<MenuRow>(window);
        HikariHopper.Views.Controls.RetroMenuItem Item(HikariHopper.Views.Controls.MenuBarButton title, string text) => menus.MenuFor(title).Items
            .OfType<HikariHopper.Views.Controls.RetroMenuItem>().Single(item => item.IsVisible && item.Text == text);
        string[] edit = ["Copy", "Copy name", "Copy path", "Select all", "Search current location…"];
        string[] view = ["List view", "Folders pane"];
        // The files, all selected: their items are on.
        tab.SelectAllEntries();
        TestWait.Pump(50);
        Assert.True(tab.HasSelection);
        Assert.All(edit, text => Assert.True(Item(menus.EditButton, text).IsEnabled, text));
        Assert.All(view, text => Assert.True(Item(menus.ViewButton, text).IsEnabled, text));

        // The world: with the files still selected behind it, Edit has only the world's own items, View's are off, and so
        // are their shortcuts; the World switch stays on.
        tab.ShowWorld();
        TestWait.Pump(100);
        Assert.True(tab.HasSelection);
        Assert.Equal(["Undo", "Redo", "-", "Settings…"], menus.MenuFor(menus.EditButton).Items.Cast<Control>().Where(item => item.IsVisible)
            .Select(item => (item as HikariHopper.Views.Controls.RetroMenuItem)?.Text ?? "-"));
        Assert.All([.. view, "Grid view"], text => Assert.False(Item(menus.ViewButton, text).IsEnabled, text));
        Assert.True(Item(menus.EditButton, "Settings…").IsEnabled);
        Assert.True(Item(menus.ViewButton, "World").IsEnabled);
        window.KeyPressQwerty(PhysicalKey.C, RawInputModifiers.Control | RawInputModifiers.Shift);
        window.KeyReleaseQwerty(PhysicalKey.C, RawInputModifiers.Control | RawInputModifiers.Shift);
        TestWait.Pump(50);
        Assert.Null(Clipboard.Text);

        // Back on the files, they're on again.
        tab.ShowFiles();
        TestWait.Pump(100);
        Assert.All(edit, text => Assert.True(Item(menus.EditButton, text).IsEnabled, text));
        window.KeyPressQwerty(PhysicalKey.C, RawInputModifiers.Control | RawInputModifiers.Shift);
        window.KeyReleaseQwerty(PhysicalKey.C, RawInputModifiers.Control | RawInputModifiers.Shift);
        TestWait.Until(() => Clipboard.Text is not null, "the paths copied");
        window.Close();
    }

    [AvaloniaFact]
    public void Settings_opens_over_the_world_in_a_window_of_its_own_and_the_world_keeps_drawing()
    {
        var (window, session) = OpenWindow();
        ExplorerViewModel tab = session.Tabs.ActiveBridge;
        tab.ShowWorld();
        TestWait.Pump(300);
        WorldView world = Find<WorkspaceView>(window).World!;
        Assert.True(world.Viewport.IsVisible);
        MenuRow menus = Find<MenuRow>(window);
        Control backdrop = ModalOverlay.BackdropOf(window)!;

        // In a pane of its own over the window's content: the view isn't covered, nothing is blurred, and the window
        // is blocked as under any dialog.
        menus.OpenSettings();
        TestWait.Pump(300);
        SettingsDialog settings = menus.Settings!;
        TopLevel pane = TopLevel.GetTopLevel(settings)!;
        Assert.NotSame(window, pane);
        Assert.True(ModalOverlay.IsOpen(window));
        Assert.False(ModalOverlay.IsDrawnIn(window));
        Assert.False(world.Covered);
        Assert.True(world.Viewport.IsVisible);
        Assert.True(backdrop.Effect is null or Avalonia.Media.BlurEffect { Radius: 0 });
        Assert.Equal(backdrop.Bounds.Size, pane.ClientSize);
        Assert.Equal(Avalonia.VisualExtensions.PointToScreen(backdrop, default), ((Window)pane).Position);

        // Closed as a window (Alt+F4), it closes Settings, and goes with it.
        ((Window)pane).Close();
        TestWait.Pump(50);
        Assert.False(settings.IsOpen);
        Assert.False(ModalOverlay.IsOpen(window));
        TestWait.Pump(400);
        Assert.False(pane.IsVisible);
        Assert.True(world.Viewport.IsVisible);

        // Shown again; with the keyboard on the window behind (its title bar clicked), Escape still closes it.
        menus.OpenSettings();
        TestWait.Pump(300);
        Assert.True(settings.IsOpen);
        TopLevel again = TopLevel.GetTopLevel(settings)!;
        Assert.NotSame(window, again);
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        TestWait.Pump(400);
        Assert.False(settings.IsOpen);
        Assert.False(again.IsVisible);
        Assert.False(ModalOverlay.IsOpen(window));

        // On the files' side it's drawn in the window, over its blurred content, as before.
        tab.ShowFiles();
        TestWait.Pump(100);
        menus.OpenSettings();
        TestWait.Pump(300);
        Assert.Same(window, TopLevel.GetTopLevel(settings));
        Assert.True(ModalOverlay.IsDrawnIn(window));
        Assert.True(backdrop.Effect is Avalonia.Media.BlurEffect { Radius: > 0 });
        settings.Close();
        TestWait.Pump(400);
        window.Close();
    }

    [AvaloniaFact]
    public void The_start_pages_globe_opens_a_game_with_a_world_on_its_World_side()
    {
        string rdr2 = MakeRdr2();
        string gta = MakeGame("Grand Theft Auto V", "GTA5.exe");
        AppSettings.SetString(Rdr2Game.RootKey, rdr2);
        AppSettings.SetString(Gta5Game.LegacyRootKey, gta);
        var real = LoadHook!;
        LoadHook = path => Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar) == Path.GetFullPath(gta).TrimEnd(Path.DirectorySeparatorChar)
            ? FakeLoadedGame(path) : real(path);
        var session = new ExplorerSession();
        var window = new MainWindow { Width = 1360, Height = 840 };
        session.Attach(window);
        window.Show();
        TestWait.Pump(100);
        LauncherRow[] rows = [.. window.GetVisualDescendants().OfType<LauncherRow>()];
        // Both games' set-up rows have it.
        LauncherRow red = rows.Single(row => row.Entry.Game.Id == Rdr2Game.Id);
        LauncherRow legacy = rows.Single(row => row.Entry.Game.Id == Gta5Game.Id && row.Entry.SetUp);
        Assert.NotNull(red.WorldButton);
        Assert.NotNull(legacy.WorldButton);

        ExplorerViewModel tab = session.Tabs.ActiveBridge;
        // On its World side as soon as the load is done: its files are never shown in between.
        bool? inWorldWhenLoaded = null;
        tab.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ExplorerViewModel.GameLoading) && !tab.GameLoading && tab.HasGame)
                inWorldWhenLoaded ??= tab.InWorld;
        };
        legacy.WorldButton!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        TestWait.Until(() => tab.HasGame && !tab.GameLoading, "the game to load");
        Assert.True(inWorldWhenLoaded);
        TestWait.Pump(100);
        Assert.True(tab.InWorld);
        Assert.Equal("World", tab.TabTitle);
        // Back is its files, at its root.
        tab.GoBack();
        Assert.False(tab.InWorld);
        window.Close();
    }

    [AvaloniaFact]
    public void Until_its_index_is_ready_the_world_shows_its_loading_screen_and_opens_by_itself()
    {
        using var release = new ManualResetEventSlim();
        GameWorld.Builder = (root, _, _, report, _) =>
        {
            report(new WorldProgress("Reading the maps", .42));
            release.Wait(TimeSpan.FromSeconds(20));
            return EmptyWorld(root);
        };
        var (window, session) = OpenWindow();
        ExplorerViewModel tab = session.Tabs.ActiveBridge;
        // Not started as the game opened, while only its files are browsed: once the world is first shown.
        TestWait.Pump(200);
        Assert.False(tab.WorldPreparing);
        Assert.Null(tab.WorldProgress);
        tab.ShowWorld();
        TestWait.Until(() => tab.WorldProgress is not null, "the world's index to report");
        Assert.True(tab.WorldPreparing);
        Assert.False(tab.WorldReady);
        TestWait.Pump(100);
        WorldView world = Find<WorkspaceView>(window).World!;
        Assert.True(world.Cover.IsVisible);
        Assert.False(world.Viewport.IsVisible);
        Assert.Equal("READING THE MAPS", world.Loading.Title);
        Assert.Equal("Preparing the world", world.Loading.Detail);
        Assert.Equal(.42, world.Loading.Progress);
        Assert.Equal("42%", world.Loading.ProgressText);
        Assert.Equal("Preparing the world", Find<StatusBar>(window).WorldText.Text);
        // The switch still works meanwhile.
        tab.ShowFiles();
        TestWait.Pump(50);
        Assert.False(world.Cover.IsVisible);
        tab.ShowWorld();

        release.Set();
        tab.EnsureWorld();
        TestWait.Until(() => tab.WorldReady || tab.WorldFailure is not null, "the world's index");
        Assert.Null(tab.WorldFailure);
        TestWait.Pump(100);
        Assert.False(world.Cover.IsVisible);
        Assert.Equal("0 maps · 0 placements", tab.WorldStatus);
        window.Close();
    }

    [AvaloniaFact]
    public void Until_the_shaders_have_compiled_the_world_shows_its_loading_screen_and_the_window_stays_responsive()
    {
        var compiled = new TaskCompletionSource();
        WorldView.GpuReady = () => compiled.Task;
        var (window, session) = OpenWindow();
        ExplorerViewModel tab = session.Tabs.ActiveBridge;
        tab.EnsureWorld();
        TestWait.Until(() => tab.WorldReady, "the world's index");
        tab.ShowWorld();
        TestWait.Pump(300);
        // The index is ready, but the viewport, which would wait for the shaders on the UI thread, stays hidden.
        WorldView world = Find<WorkspaceView>(window).World!;
        Assert.True(world.Cover.IsVisible);
        Assert.False(world.Viewport.IsVisible);
        Assert.Equal("COMPILING SHADERS", world.Loading.Title);
        Assert.Equal("Preparing the world", world.Loading.Detail);
        Assert.Null(world.Loading.Progress);

        // Compiled, the world opens by itself.
        compiled.SetResult();
        TestWait.Until(() => world.Viewport.IsVisible, "the world's view");
        Assert.False(world.Cover.IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void Once_its_index_is_ready_the_world_streams_into_its_view_until_the_game_closes()
    {
        var (window, session) = OpenWindow();
        ExplorerViewModel tab = session.Tabs.ActiveBridge;
        tab.EnsureWorld();
        TestWait.Until(() => tab.WorldReady || tab.WorldFailure is not null, "the world's index");
        tab.ShowWorld();
        TestWait.Pump(50);
        WorldView world = Find<WorkspaceView>(window).World!;
        Assert.True(world.Viewport.World);
        Assert.NotNull(world.Streamer);
        WorldStreamer streamer = world.Streamer!;
        // The files side pauses it, keeping what it streamed.
        tab.ShowFiles();
        TestWait.Pump(50);
        Assert.Same(streamer, world.Streamer);
        tab.CloseWorkspace();
        TestWait.Pump(50);
        Assert.Null(world.Streamer);
        window.Close();
    }

    [AvaloniaFact]
    public void A_picked_placements_menu_names_it_jumps_to_its_files_and_copies_it()
    {
        var (window, session) = OpenWindow();
        ExplorerViewModel tab = session.Tabs.ActiveBridge;
        tab.EnsureWorld();
        TestWait.Until(() => tab.WorldReady || tab.WorldFailure is not null, "the world's index");
        string map = Write(Path.Combine(tab.Provider.GamePath, "x64", "val_02__strm_0.ymap"), "map");
        tab.ShowWorld();
        TestWait.Pump(50);
        WorldView world = Find<WorkspaceView>(window).World!;
        var placement = new WorldPlacement("val_bank", "val_02__strm_0.ymap · entity 50", null,
            new WorldFile("x64/val_02__strm_0.ymap", 3), new System.Numerics.Vector3(-306.42f, 771.15f, 120.61f));
        world.OpenMenu(placement, new Avalonia.Point(200, 150));
        TestWait.Pump(50);
        Assert.NotNull(world.Menu);
        List<TextBlock> texts = [.. world.Menu!.GetVisualDescendants().OfType<TextBlock>()];
        Assert.Equal("val_bank", texts[0].Text);
        Assert.Equal("val_02__strm_0.ymap · entity 50", texts[1].Text);
        List<PartsPanel.MenuRowItem> items = [.. world.Menu.GetVisualDescendants().OfType<PartsPanel.MenuRowItem>()];
        Assert.Equal(["Open model", "Show model in Files", "Show map file in Files", "Copy name", "Copy coordinates"], items.Select(item => item.Text));
        // Its model wasn't found: what needs it is off.
        Assert.False(items[0].IsEnabled);
        Assert.False(items[1].IsEnabled);
        Assert.True(items[2].IsEnabled);

        world.OpenMenu(placement, new Avalonia.Point(200, 150));
        TestWait.Pump(50);
        items = [.. world.Menu!.GetVisualDescendants().OfType<PartsPanel.MenuRowItem>()];
        items[4].Trigger();
        Assert.Equal("-306.42, 771.15, 120.61", Clipboard.Text);
        Assert.Null(world.Menu);

        // The map file shown in its folder, selected; Back returns to the world.
        world.OpenMenu(placement, new Avalonia.Point(200, 150));
        TestWait.Pump(50);
        items = [.. world.Menu!.GetVisualDescendants().OfType<PartsPanel.MenuRowItem>()];
        items[2].Trigger();
        Settle([tab]);
        Assert.False(tab.InWorld);
        Assert.Equal(["val_02__strm_0.ymap"], tab.EntriesModel.Where(item => item.Selected).Select(item => item.Name));
        tab.GoBack();
        Assert.True(tab.InWorld);
        Assert.True(File.Exists(map));
        window.Close();
    }

    [AvaloniaFact]
    public void A_file_shown_inside_one_of_the_games_RPFs_keeps_its_world_and_Back_returns_to_it()
    {
        var (window, session) = OpenWindow();
        ExplorerViewModel tab = session.Tabs.ActiveBridge;
        tab.EnsureWorld();
        TestWait.Until(() => tab.WorldReady || tab.WorldFailure is not null, "the world's index");
        SaveArchive(Path.Combine(tab.Provider.GamePath, "x64", "levels.rpf"), ("maps/val_02__strm_0.ymap", Bytes("map")));
        tab.ShowWorld();
        TestWait.Pump(50);
        WorldView world = Find<WorkspaceView>(window).World!;
        WorldStreamer streamer = world.Streamer!;
        tab.ShowWorldFile(new WorldFile("x64/levels.rpf/maps/val_02__strm_0.ymap", 3));
        Settle([tab]);
        TestWait.Pump(50);
        Assert.False(tab.InWorld);
        Assert.Equal(["val_02__strm_0.ymap"], tab.EntriesModel.Where(item => item.Selected).Select(item => item.Name));
        // The world is the game's, not the folder's: it stays, streamed as it was.
        Assert.True(tab.WorldReady);
        Assert.Same(streamer, world.Streamer);
        tab.GoBack();
        TestWait.Pump(50);
        Assert.True(tab.InWorld);
        Assert.True(tab.WorldReady);
        Assert.Same(streamer, world.Streamer);
        // And the files again where they were left.
        tab.ShowFiles();
        Settle([tab]);
        Assert.Contains("val_02__strm_0.ymap", ListedNames(tab));
        window.Close();
    }

    [AvaloniaFact]
    public void Open_model_opens_it_in_a_tab_of_its_own_and_the_world_stays()
    {
        var (window, session) = OpenWindow();
        ExplorerViewModel tab = session.Tabs.ActiveBridge;
        tab.EnsureWorld();
        TestWait.Until(() => tab.WorldReady || tab.WorldFailure is not null, "the world's index");
        SaveArchive(Path.Combine(tab.Provider.GamePath, "x64", "props.rpf"), ("sign.ydr", ShaderValuesTests.Triangle()));
        tab.ShowWorld();
        TestWait.Pump(50);
        WorldStreamer streamer = Find<WorkspaceView>(window).World!.Streamer!;

        // In a file's tab, on the game's files.
        tab.OpenWorldModel(new WorldFile("x64/props.rpf/sign.ydr", 1));
        Settle([.. session.Tabs.Tabs]);
        TestWait.Pump(50);
        Assert.Equal(2, session.Tabs.Tabs.Count);
        ExplorerViewModel opened = session.Tabs.Tabs[1];
        Assert.Same(opened, session.Tabs.ActiveBridge);
        Assert.True(opened.IsModelTab);
        Assert.NotNull(session.ModelViewer);
        Assert.False(opened.InWorld);
        Assert.Equal(["sign.ydr"], opened.EntriesModel.Where(item => item.Selected).Select(item => item.Name));
        // The world stays in its tab, streamed as it was.
        Assert.True(tab.InWorld);
        Assert.True(tab.WorldReady);
        // Back from the model, it's where it was.
        opened.GoBack();
        TestWait.Pump(50);
        Assert.True(tab.InWorld);
        Assert.Same(streamer, Find<WorkspaceView>(window).World!.Streamer);
        window.Close();
    }

    [AvaloniaFact]
    public void A_world_that_cant_be_prepared_says_why()
    {
        GameWorld.Builder = (_, _, _, _, _) => throw new InvalidDataException("The game's content files couldn't be read");
        var (window, session) = OpenWindow();
        ExplorerViewModel tab = session.Tabs.ActiveBridge;
        tab.EnsureWorld();
        TestWait.Until(() => tab.WorldFailure is not null, "the world's index to fail");
        tab.ShowWorld();
        TestWait.Pump(100);
        WorldView world = Find<WorkspaceView>(window).World!;
        Assert.True(world.Cover.IsVisible);
        Assert.Equal("COULDN'T PREPARE THE WORLD", world.Loading.Title);
        Assert.Equal("The game's content files couldn't be read", world.Loading.Detail);
        Assert.False(world.Loading.IsRunning);
        window.Close();
    }

    [AvaloniaFact]
    public void A_world_with_DLC_levels_is_shown_at_the_one_picked_above_the_status_bar_and_lets_go_of_the_last()
    {
        var built = new System.Collections.Concurrent.ConcurrentQueue<WorldDlcLevel>();
        GameWorld.Builder = (root, _, level, _, _) =>
        {
            built.Enqueue(level);
            return new LevelledWorld(root);
        };
        var (window, session) = OpenWindow();
        ExplorerViewModel tab = session.Tabs.ActiveBridge;
        tab.EnsureWorld();
        TestWait.Until(() => tab.WorldReady, "the world's index");
        tab.ShowWorld();
        TestWait.Pump(100);
        StatusBar status = Find<StatusBar>(window);
        Assert.True(status.LevelWell.IsVisible);
        // None picked yet: the base game.
        Assert.Equal("Base game", status.LevelButton.Text);
        var first = (LevelledWorld)tab.WorldIndex!;
        TestWait.Until(() => Find<WorkspaceView>(window).World!.Streamer is not null, "the world to stream");

        // Its menu: the base game, then the updates in the order they came out, by their names (Cayo Perico's Enhanced
        // companion with it, the patch packs left out); the level shown ticked.
        status.ToggleLevels();
        TestWait.Pump(50);
        Assert.NotNull(status.LevelMenu);
        Assert.True(status.LevelButton.Sunken);
        // Above its button, the whole menu, rows and all.
        HikariHopper.Views.Controls.DropdownWindow menu = status.LevelMenu!;
        double scale = window.RenderScaling;
        PixelPoint well = status.LevelWell.PointToScreen(new Point(0, 0));
        double bottom = menu.Position.Y + (menu.ClientSize.Height - Ui.Theme.MenuShadowMargin.Bottom) * scale;
        Assert.True(bottom <= well.Y, $"menu {menu.Position.Y} to {bottom}, well at {well.Y}");
        // Its right edge on the well's, so it covers nothing beside it (the time of day).
        double right = menu.Position.X + (menu.ClientSize.Width - Ui.Theme.MenuShadowMargin.Right) * scale;
        double wellRight = well.X + status.LevelWell.Bounds.Width * scale;
        Assert.True(Math.Abs(right - wellRight) <= 1, $"menu's right edge at {right}, well's at {wellRight}");
        Assert.True(menu.ClientSize.Height > 4 * Ui.Theme.MenuItemHeight, $"menu {menu.ClientSize.Height} tall");
        HikariHopper.Views.Controls.ChoiceRow[] rows = [.. status.LevelMenu!.GetVisualDescendants().OfType<HikariHopper.Views.Controls.ChoiceRow>()];
        Assert.Equal(["Base game", "Beach Bum", "Further Adventures in Finance and Felony", "The Cayo Perico Heist"], rows.Select(row => row.Text));
        Assert.Equal(["", "mpbeach", "mpexecutive", "mpheist4"], rows.Select(row => row.Note));
        Assert.Equal([true, false, false, false], rows.Select(row => row.Chosen));

        // Picking one makes its index, the camera kept, and lets go of the last once its streamer stopped.
        WorldSpot spot = tab.WorldSpot;
        rows[2].Trigger();
        TestWait.Pump(50);
        Assert.Null(status.LevelMenu);
        TestWait.Until(() => tab.WorldReady && tab.WorldIndex != first, "the level's index");
        Assert.Equal("Further Adventures in Finance and Felony", status.LevelButton.Text);
        Assert.Equal([WorldDlcLevel.Base, WorldDlcLevel.Through("mpexecutive")], built);
        Assert.Equal(spot, tab.WorldSpot);
        TestWait.Until(() => first.Closed, "the last level's index to close");
        Assert.False(((LevelledWorld)tab.WorldIndex!).Closed);

        // The level is the folder's: the world opens at it next time.
        GameWorld.ForgetAll();
        Assert.Equal(WorldDlcLevel.Through("mpexecutive"), GameWorld.ForGame(tab.WorldIndex!.Root, Rdr2Keys.Bundled).Level);
        window.Close();
    }

    [AvaloniaFact]
    public void The_DLC_levels_menu_scrolls_with_the_apps_scrollbar_from_the_level_shown()
    {
        // The game's content packs, in their load order.
        string[] packs = ("mpbeach mpchristmas mpvalentines mpbusiness mpbusiness2 mphipster mpindependence mppilot mplts mpchristmas2 mpheist mpluxe "
            + "mpluxe2 mpreplay mplowrider mphalloween mpapartment mpxmas_604490 mpjanuary2016 mpvalentines2 mplowrider2 mpexecutive mpstunt mpbiker "
            + "mpimportexport mpspecialraces mpgunrunning mpairraces mpsmuggler mpchristmas2017 mpassault mpbattle mpchristmas2018 mpvinewood mpheist3 "
            + "mpsum mpheist4 mptuner mpsecurity mpg9ec mpsum2 mpchristmas3 mp2023_01 mp2023_02 mp2024_01 mp2024_02 spupgrade").Split(' ');
        GameWorld.Builder = (root, _, _, _, _) => new LevelledWorld(root, [.. packs.Select(pack => (pack, true))]);
        var (window, session) = OpenWindow();
        ExplorerViewModel tab = session.Tabs.ActiveBridge;
        tab.EnsureWorld();
        TestWait.Until(() => tab.WorldReady, "the world's index");
        tab.SetWorldLevel(tab.WorldLevels.Single(level => level.Folder == "mpsmuggler"));
        TestWait.Until(() => tab.WorldReady, "the level's index");
        tab.ShowWorld();
        TestWait.Pump(100);
        StatusBar status = Find<StatusBar>(window);
        status.ToggleLevels();
        TestWait.Pump(100);
        HikariHopper.Views.Controls.DropdownWindow menu = status.LevelMenu!;
        ScrollViewer scroller = menu.GetVisualDescendants().OfType<ScrollViewer>().Single();
        HikariHopper.Views.Controls.QuietScrollBar bar = scroller.GetVisualDescendants().OfType<HikariHopper.Views.Controls.QuietScrollBar>().Single();
        // Scrolled to the level shown, which is in view.
        Assert.True(scroller.Offset.Y > 0, $"offset {scroller.Offset.Y}");
        HikariHopper.Views.Controls.ChoiceRow shown = menu.GetVisualDescendants().OfType<HikariHopper.Views.Controls.ChoiceRow>().Single(row => row.Note == "mpsmuggler");
        double top = shown.TranslatePoint(new Point(0, 0), scroller)!.Value.Y;
        Assert.InRange(top, 0, scroller.Bounds.Height - shown.Bounds.Height);
        // Its thumb dragged to the bottom shows the oldest levels.
        Point start = bar.TranslatePoint(new Point(bar.Bounds.Width / 2, bar.Bounds.Height * (scroller.Offset.Y + scroller.Viewport.Height / 2) / scroller.Extent.Height), menu)!.Value;
        Point end = bar.TranslatePoint(new Point(bar.Bounds.Width / 2, bar.Bounds.Height - 1), menu)!.Value;
        menu.MouseDown(start, MouseButton.Left);
        menu.MouseMove(new Point(start.X, (start.Y + end.Y) / 2), RawInputModifiers.LeftMouseButton);
        menu.MouseMove(end, RawInputModifiers.LeftMouseButton);
        menu.MouseUp(end, MouseButton.Left);
        TestWait.Pump(50);
        Assert.Equal(scroller.Extent.Height - scroller.Viewport.Height, scroller.Offset.Y, 1);
        window.Close();
    }

    // A world with DLC levels and nothing in it, which says when it's closed.
    private sealed class LevelledWorld(string root, (string Folder, bool Content)[]? packs = null) : WorldIndex(root, 0, new HikariHopper.Rendering.World.WorldLodGraph([]))
    {
        public volatile bool Closed;

        public override IReadOnlyList<WorldLevel> Levels { get; } =
            GtaDlcLevels.From(packs ?? [("patchday1ng", false), ("mpbeach", true), ("mpexecutive", true), ("mpheist4", true), ("mpheist4_g9ec", true)]);

        public override WorldAsset LoadAsset(HikariHopper.Rendering.World.WorldAssetKey key) => throw new FileNotFoundException();

        public override Func<HikariHopper.Rendering.World.WorldLodNode, CancellationToken, HikariHopper.Rendering.World.WorldLodNode>? CreateGrass() => null;

        public override WorldFile? Locate(uint hash, byte extension) => null;

        public override string NameOf(uint hash) => $"0x{hash:X8}";

        public override Rendering.World.WorldEnvironment CreateEnvironment() => Rendering.World.WorldEnvironment.None;

        protected override void Close() => Closed = true;
    }
}
