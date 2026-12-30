using System.ComponentModel;
using System.Runtime.Versioning;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using HikariHopper.Core;
using HikariHopper.ViewModels;
using HikariHopper.Games.Gta5.Files;

namespace HikariHopper.Views;

/// <summary>
/// Settings, shown as a sheet over the main window, a group at a time: Games lists every installation of the
/// games in <see cref="GameCatalog"/>, bound to the shared <see cref="Core.GamePathSettings"/>; Display has what the 3D
/// views draw on (the graphics card), their render scale and frame rate, and Graphics how they draw
/// (<see cref="GraphicsSettings"/>), both the same in every viewer. World has the camera and object placement. Startup has what
/// the app does when it starts, and the start page's recent games; Updates has the version, Check now and the
/// check at startup; Cache rebuilds or deletes the texture and search indexes.
/// Every change is saved as it is made.
/// </summary>
[SupportedOSPlatform("windows")]
public partial class SettingsDialog : ModalSheet
{
    private readonly ExplorerTabsViewModel tabs;
    private Func<Control, Task>? checkForUpdatesNow;

    public SettingsDialog()
        : this(new ExplorerTabsViewModel())
    {
    }

    public SettingsDialog(ExplorerTabsViewModel tabs)
    {
        this.tabs = tabs;
        InitializeComponent();

        BuildGameRows();
        BuildGraphics();
        BuildDebug();
        BuildCamera();
        KeepPlacingSwitch.Toggled += (_, _) => WorldToolSettings.KeepPlacing = KeepPlacingSwitch.IsOn;
        foreach (string names in new[] { "Original", "Friendly" })
            FlagNamesSwitch.Sides.Add(new Controls.SwitchSide { Text = names, Width = 82, Label = names });
        FlagNamesSwitch.RefreshSides();
        FlagNamesSwitch.SideRequested += (_, side) =>
        {
            WorldToolSettings.ExactFlags = side == 0;
            FlagNamesSwitch.SelectedIndex = side;
        };
        Avalonia.Automation.AutomationProperties.SetName(FlagNamesSwitch, "Flag names");
        OpenLastGame.Toggled += (_, _) => GameSettings.OpenLastGameOnStartup = OpenLastGame.IsOn;
        CheckForUpdates.Toggled += (_, _) => Infrastructure.Updates.CheckOnStartup = CheckForUpdates.IsOn;
        ClearRecents.Click += (_, _) => tabs.ClearRecentGames();
        CheckNow.IsEnabled = false;
        CheckNow.Click += async (_, _) =>
        {
            if (CheckForUpdatesNow is { } check)
                await check(this);
            RefreshUpdates();
        };
        foreach (SettingsGroupRow group in Groups)
            group.Chosen += (_, _) => ShowGroup(group);
        GamePaths.PathsChanged += (_, _) => RefreshGameRows();
        WireCache();
        tabs.PropertyChanged += OnTabsChanged;
        Refresh();
    }

    public GamePathSettings GamePaths => tabs.GamePathSettings;

    /// <summary>
    /// Checks for updates by hand, over the sheet it is given; the menu row sets it, and Check now is off without it.
    /// </summary>
    internal Func<Control, Task>? CheckForUpdatesNow
    {
        get => checkForUpdatesNow;
        set
        {
            checkForUpdatesNow = value;
            CheckNow.IsEnabled = value is not null;
        }
    }

    /// <summary>The rail's groups, top to bottom.</summary>
    internal IReadOnlyList<SettingsGroupRow> Groups => [GamesGroup, DisplayGroup, GraphicsGroup, WorldGroup, StartupGroup, UpdatesGroup, CacheGroup, DebugGroup];

    /// <summary>The group shown, by its label.</summary>
    internal string Group => Groups.First(group => group.Selected).Label;

    /// <summary>Shows <paramref name="group"/>'s page and marks it in the rail.</summary>
    internal void ShowGroup(SettingsGroupRow group)
    {
        foreach (SettingsGroupRow each in Groups)
            each.Selected = each == group;
        GamesPage.IsVisible = group == GamesGroup;
        DisplayPage.IsVisible = group == DisplayGroup;
        GraphicsPage.IsVisible = group == GraphicsGroup;
        WorldPage.IsVisible = group == WorldGroup;
        StartupPage.IsVisible = group == StartupGroup;
        UpdatesPage.IsVisible = group == UpdatesGroup;
        CachePage.IsVisible = group == CacheGroup;
        DebugPage.IsVisible = group == DebugGroup;
    }

    // ---------------- Cache ----------------

    /// <summary>The folder both caches live in.</summary>
    internal static string CacheRoot => Path.GetDirectoryName(AppCache.Folder)!;

    /// <summary>Opens a folder in Explorer; tests replace it.</summary>
    internal static Func<TopLevel?, DirectoryInfo, Task> OpenFolder { get; set; } =
        async (top, folder) =>
        {
            if (top is not null)
                await top.Launcher.LaunchDirectoryInfoAsync(folder);
        };

    /// <summary>The last cache button's work, done once its button is back; for tests.</summary>
    internal Task CacheWork { get; private set; } = Task.CompletedTask;

    private void WireCache()
    {
        RebuildTextures.Click += (_, _) => CacheWork = RunCache(RebuildTextures, DeleteTextures, "Rebuilding…",
            GameTextures.RebuildCache);
        DeleteTextures.Click += (_, _) => CacheWork = RunCache(DeleteTextures, RebuildTextures, "Deleting…",
            () => Task.FromResult(GameTextures.DeleteCache()));
        RebuildSearch.Click += (_, _) => CacheWork = RunCache(RebuildSearch, DeleteSearch, "Rebuilding…",
            async () => { await Core.Search.SearchIndex.RebuildAll(); return true; });
        DeleteSearch.Click += (_, _) => CacheWork = RunCache(DeleteSearch, RebuildSearch, "Deleting…",
            () => Task.FromResult(Core.Search.SearchIndex.DeleteCache()));
        CacheFolderText.Text = CacheRoot;
        OpenCacheFolder.Click += async (_, _) =>
        {
            DirectoryInfo folder = Directory.CreateDirectory(CacheRoot);
            await OpenFolder(TopLevel.GetTopLevel(this), folder);
        };
    }

    /// <summary>Each cache's size on disk, under its name: what its Delete would free.</summary>
    internal void RefreshCacheSizes()
    {
        TexturesRow.Detail = SizeText(GameTextures.CacheSize);
        SearchRow.Detail = SizeText(Core.Search.SearchIndex.CacheSize);

        static string SizeText(long bytes) => bytes == 0 ? "Empty" : Formatting.FormatSize(bytes);
    }

    /// <summary>How long a cache button says how it went before it's back.</summary>
    internal static TimeSpan CacheResultShown { get; set; } = TimeSpan.FromSeconds(1.5);

    /// <summary>
    /// Runs a cache job off the UI thread. Its row's buttons are off meanwhile, the one pressed saying what it does;
    /// then it says Done, In use when a file couldn't go, or Failed, for a moment; and its row is back, whatever
    /// happened.
    /// </summary>
    private async Task RunCache(Controls.ChromeToolButton pressed, Controls.ChromeToolButton other, string doing, Func<Task<bool>> job)
    {
        string label = pressed.Text;
        pressed.IsEnabled = other.IsEnabled = false;
        pressed.Text = doing;
        try
        {
            string outcome;
            try
            {
                outcome = await Task.Run(job) ? "Done" : "In use";
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                outcome = "In use";
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                outcome = "Failed";
            }
            pressed.Text = outcome;
            RefreshCacheSizes();
            await Task.Delay(CacheResultShown);
        }
        finally
        {
            pressed.Text = label;
            pressed.IsEnabled = other.IsEnabled = true;
        }
    }

    /// <summary>The installation rows, in catalogue order.</summary>
    internal IReadOnlyList<GamePathRow> Rows =>
        [.. GameRows.Children.OfType<SettingsCard>().SelectMany(card => card.Rows.OfType<GamePathRow>())];

    protected override void OnPresented() => Refresh();

    private void OnTabsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ExplorerTabsViewModel.RecentGames))
            RefreshRecents();
    }

    private void BuildGameRows()
    {
        // A card per game, under its name.
        foreach (SupportedGame game in GameCatalog.Games)
        {
            GameRows.Children.Add(new TextBlock
            {
                Text = game.Title.ToUpperInvariant(),
                Margin = new Avalonia.Thickness(2, GameRows.Children.Count == 0 ? 2 : 22, 0, 10),
                Classes = { "section" },
            });
            var card = new SettingsCard();
            GameRows.Children.Add(card);
            foreach (GameEditionInfo edition in game.Editions)
            {
                var row = new GamePathRow
                {
                    // A game with one edition: the row is the game's.
                    Title = edition.Title.Length > 0 ? edition.Title : edition.Game.Title,
                    Edition = edition.Id,
                    ExpectedExecutable = GameSettings.GameExecutable(edition.Id),
                };
                string id = edition.Id;
                row.PathCommitted += (_, path) => GamePaths.SetPath(id, path);
                row.BrowseRequested += async (_, _) => await GamePaths.Browse(id);
                card.Rows.Add(row);
            }
        }
        RefreshGameRows();
    }

    // The display and graphics pages' switches: each side of Shadows past Off a resolution, each of Texture filtering an
    // anisotropy.
    private void BuildGraphics()
    {
        AntialiasingSwitch.Toggled += (_, _) => GraphicsSettings.Antialiasing = AntialiasingSwitch.IsOn;
        BloomSwitch.Toggled += (_, _) => GraphicsSettings.Bloom = BloomSwitch.IsOn;
        AmbientOcclusionSwitch.Toggled += (_, _) => GraphicsSettings.AmbientOcclusion = AmbientOcclusionSwitch.IsOn;
        ShadowSwitch.Sides.Add(new Controls.SwitchSide { Text = "Off", Width = 44, Label = "No shadows" });
        foreach ((string name, int resolution) in new[] { "Medium", "High", "Ultra" }.Zip(GraphicsSettings.ShadowResolutions))
            ShadowSwitch.Sides.Add(new Controls.SwitchSide
            {
                Text = name,
                Width = name.Length * 8 + 16,
                Label = $"{name} shadows",
                ToolTip = $"{name}: shadow maps {resolution} texels a side",
            });
        ShadowSwitch.RefreshSides();
        ShadowSwitch.SideRequested += (_, side) =>
        {
            if (side > 0)
                GraphicsSettings.ShadowResolution = GraphicsSettings.ShadowResolutions[side - 1];
            GraphicsSettings.Shadows = side > 0;
            RefreshGraphics();
        };
        foreach (int scale in GraphicsSettings.RenderScales)
            ScaleSwitch.Sides.Add(new Controls.SwitchSide
            {
                Text = $"{scale}%",
                Width = scale >= 100 ? 50 : 44,
                Label = $"Drawn at {scale}% of the window's size",
                ToolTip = scale > 100 ? $"{scale}%: supersampled, sharper and slower" : scale < 100 ? $"{scale}%: faster and softer" : "",
            });
        ScaleSwitch.RefreshSides();
        ScaleSwitch.SideRequested += (_, side) =>
        {
            GraphicsSettings.RenderScale = GraphicsSettings.RenderScales[side];
            RefreshGraphics();
        };
        FrameRateSwitch.Sides.Add(new Controls.SwitchSide
        {
            Text = "Display",
            Width = 72,
            Label = "The display's frame rate",
            ToolTip = "Display: in step with the display's refresh, or a whole fraction of it when frames take longer",
        });
        FrameRateSwitch.Sides.Add(new Controls.SwitchSide
        {
            Text = "Unlocked",
            Width = 80,
            Label = "An unlocked frame rate",
            ToolTip = "Unlocked: as fast as the GPU draws, tearing allowed",
        });
        FrameRateSwitch.RefreshSides();
        FrameRateSwitch.SideRequested += (_, side) =>
        {
            GraphicsSettings.UnlockedFrameRate = side == 1;
            RefreshGraphics();
        };
        foreach ((string name, int width) in new[] { "Low", "Medium", "High" }.Zip(GraphicsSettings.ReflectionWidths))
            ReflectionSwitch.Sides.Add(new Controls.SwitchSide
            {
                Text = name,
                Width = name.Length * 8 + 16,
                Label = $"{name} reflections",
                ToolTip = $"{name}: reflection maps {width} by {width / 2} texels",
            });
        ReflectionSwitch.RefreshSides();
        ReflectionSwitch.SideRequested += (_, side) =>
        {
            GraphicsSettings.ReflectionWidth = GraphicsSettings.ReflectionWidths[side];
            RefreshGraphics();
        };
        foreach (int anisotropy in GraphicsSettings.Anisotropies)
            FilteringSwitch.Sides.Add(new Controls.SwitchSide
            {
                Text = anisotropy == 1 ? "Trilinear" : $"{anisotropy}×",
                Width = anisotropy == 1 ? 72 : 40,
                Label = anisotropy == 1 ? "Trilinear filtering" : $"{anisotropy}× anisotropic filtering",
            });
        FilteringSwitch.RefreshSides();
        FilteringSwitch.SideRequested += (_, side) =>
        {
            GraphicsSettings.Anisotropy = GraphicsSettings.Anisotropies[side];
            RefreshGraphics();
        };
        Avalonia.Automation.AutomationProperties.SetName(AntialiasingSwitch, "Anti-aliasing");
        Avalonia.Automation.AutomationProperties.SetName(BloomSwitch, "Bloom");
        Avalonia.Automation.AutomationProperties.SetName(AmbientOcclusionSwitch, "Ambient occlusion");
        Avalonia.Automation.AutomationProperties.SetName(ShadowSwitch, "Shadows");
        Avalonia.Automation.AutomationProperties.SetName(ScaleSwitch, "Render scale");
        Avalonia.Automation.AutomationProperties.SetName(FrameRateSwitch, "Frame rate");
        Avalonia.Automation.AutomationProperties.SetName(ReflectionSwitch, "Reflections");
        Avalonia.Automation.AutomationProperties.SetName(FilteringSwitch, "Texture filtering");
    }

    // The debug page's switches: the overlay, and each of its readouts.
    private void BuildDebug()
    {
        OverlaySwitch.Toggled += (_, _) =>
        {
            DebugSettings.Overlay = OverlaySwitch.IsOn;
            RefreshDebug();
        };
        OverlayFramesSwitch.Toggled += (_, _) => DebugSettings.Frames = OverlayFramesSwitch.IsOn;
        OverlayUsageSwitch.Toggled += (_, _) => DebugSettings.Usage = OverlayUsageSwitch.IsOn;
        OverlayMemorySwitch.Toggled += (_, _) => DebugSettings.Memory = OverlayMemorySwitch.IsOn;
        OverlayCameraSwitch.Toggled += (_, _) => DebugSettings.Camera = OverlayCameraSwitch.IsOn;
        Avalonia.Automation.AutomationProperties.SetName(OverlaySwitch, "Performance overlay");
        Avalonia.Automation.AutomationProperties.SetName(OverlayFramesSwitch, "Frame rate and frame time");
        Avalonia.Automation.AutomationProperties.SetName(OverlayUsageSwitch, "GPU and CPU usage");
        Avalonia.Automation.AutomationProperties.SetName(OverlayMemorySwitch, "Video memory");
        Avalonia.Automation.AutomationProperties.SetName(OverlayCameraSwitch, "Camera rotation");
    }

    // The world camera's sliders, each kept as it's dragged, and how the mouse turns it.
    private void BuildCamera()
    {
        SpeedRow.Actions = CameraSpeed = Slider("Speed", " m/s", (1, 1000), value => CameraSettings.Speed = value, logarithmic: true);
        BoostRow.Actions = CameraBoost = Slider("Speed with Shift", "×", (1, 20), value => CameraSettings.Boost = value);
        FieldOfViewRow.Actions = CameraFieldOfView = Slider("Field of view", "°", (20, 110), value => CameraSettings.FieldOfView = value, "0");
        SensitivityRow.Actions = CameraSensitivity = Slider("Mouse sensitivity", "%", (10, 300), value => CameraSettings.Sensitivity = value, "0");
        LookSwitch.Sides.Add(new Controls.SwitchSide { Text = "Dragging", Width = 82, Label = "Dragging", ToolTip = "Hold a mouse button to look around" });
        LookSwitch.Sides.Add(new Controls.SwitchSide
        {
            Text = "Always",
            Width = 82,
            Label = "Always",
            ToolTip = "Click the world, then look around without holding a button and click what’s at the crosshair. Esc gives the pointer back.",
        });
        LookSwitch.RefreshSides();
        LookSwitch.SideRequested += (_, side) =>
        {
            CameraSettings.LookAlways = side == 1;
            RefreshCamera();
        };
        Avalonia.Automation.AutomationProperties.SetName(LookSwitch, "Look around");

        ScrubField Slider(string name, string unit, (float, float) range, Action<float> keep, string pattern = "0.#", bool logarithmic = false)
        {
            var slider = new ScrubField([], pattern, 1, unit, range) { Width = 168, Height = 26, Logarithmic = logarithmic };
            slider.Edited += (value, _) => keep(value);
            // One typed past what it can be is shown as kept.
            slider.Ended += RefreshCamera;
            Avalonia.Automation.AutomationProperties.SetName(slider, name);
            return slider;
        }
    }

    internal ScrubField CameraSpeed { get; private set; } = null!;

    internal ScrubField CameraBoost { get; private set; } = null!;

    internal ScrubField CameraFieldOfView { get; private set; } = null!;

    internal ScrubField CameraSensitivity { get; private set; } = null!;

    private void RefreshCamera()
    {
        CameraSpeed.Value = CameraSettings.Speed;
        CameraBoost.Value = CameraSettings.Boost;
        CameraFieldOfView.Value = CameraSettings.FieldOfView;
        CameraSensitivity.Value = CameraSettings.Sensitivity;
        LookSwitch.SelectedIndex = CameraSettings.LookAlways ? 1 : 0;
    }

    // What the overlay shows is dimmed, and can't be changed, while it isn't shown.
    private void RefreshDebug()
    {
        OverlaySwitch.IsOn = DebugSettings.Overlay;
        OverlayFramesSwitch.IsOn = DebugSettings.Frames;
        OverlayUsageSwitch.IsOn = DebugSettings.Usage;
        OverlayMemorySwitch.IsOn = DebugSettings.Memory;
        OverlayCameraSwitch.IsOn = DebugSettings.Camera;
        OverlayItems.IsEnabled = DebugSettings.Overlay;
        OverlayItems.Opacity = DebugSettings.Overlay ? 1 : .5;
    }

    private void RefreshGraphics()
    {
        AntialiasingSwitch.IsOn = GraphicsSettings.Antialiasing;
        BloomSwitch.IsOn = GraphicsSettings.Bloom;
        AmbientOcclusionSwitch.IsOn = GraphicsSettings.AmbientOcclusion;
        ShadowSwitch.SelectedIndex = GraphicsSettings.Shadows
            ? 1 + IndexOf(GraphicsSettings.ShadowResolutions, GraphicsSettings.ShadowResolution) : 0;
        FilteringSwitch.SelectedIndex = IndexOf(GraphicsSettings.Anisotropies, GraphicsSettings.Anisotropy);
        ScaleSwitch.SelectedIndex = IndexOf(GraphicsSettings.RenderScales, GraphicsSettings.RenderScale);
        FrameRateSwitch.SelectedIndex = GraphicsSettings.UnlockedFrameRate ? 1 : 0;
        ReflectionSwitch.SelectedIndex = IndexOf(GraphicsSettings.ReflectionWidths, GraphicsSettings.ReflectionWidth);

        static int IndexOf(IReadOnlyList<int> values, int value) => Math.Max(0, values.ToList().IndexOf(value));
    }

    /// <summary>
    /// The graphics card the views draw with, and through which API, as a line each; before any view has made the GPU,
    /// that it's chosen when the first 3D view opens.
    /// </summary>
    internal void RefreshAdapter()
    {
        if (Rendering.GpuDevice.Made is { } gpu)
        {
            HikariHopper.Gpu.AdapterInfo info = gpu.Adapter.GetInfo();
            AdapterText.Text = info.Device;
            BackendText.Text = info.BackendType switch
            {
                HikariHopper.Gpu.BackendType.D3D12 => "Direct3D 12",
                HikariHopper.Gpu.BackendType.Vulkan => "Vulkan",
                var other => other.ToString(),
            };
        }
        else
        {
            AdapterText.Text = "Not chosen yet";
            BackendText.Text = "When a 3D view first opens";
        }
    }

    private void Refresh()
    {
        GamePaths.Refresh();
        RefreshGraphics();
        RefreshDebug();
        RefreshCamera();
        RefreshAdapter();
        RefreshGameRows();
        KeepPlacingSwitch.IsOn = WorldToolSettings.KeepPlacing;
        FlagNamesSwitch.SelectedIndex = WorldToolSettings.ExactFlags ? 0 : 1;
        OpenLastGame.IsOn = GameSettings.OpenLastGameOnStartup;
        RefreshRecents();
        RefreshUpdates();
        RefreshCacheSizes();
    }

    private void RefreshUpdates()
    {
        CheckForUpdates.IsOn = Infrastructure.Updates.CheckOnStartup;
        VersionRow.Title = $"HikariHopper {StartPage.AppVersion}";
    }

    private void RefreshGameRows()
    {
        foreach (GamePathRow row in Rows)
        {
            row.GamePath = GamePaths.PathFor(row.Edition);
            row.PathValid = GamePaths.IsValid(row.Edition);
            row.Problem = row.PathValid ? GameSettings.InstallationProblem(row.GamePath, row.Edition) ?? "" : "";
        }
    }

    private void RefreshRecents()
    {
        int count = tabs.RecentGames.Count;
        RecentRow.Detail = count switch
        {
            0 => "None",
            1 => "1 game",
            _ => $"{count} games",
        };
        ClearRecents.IsEnabled = count > 0;
    }
}
