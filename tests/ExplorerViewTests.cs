using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Hikari;
using HikariHopper.ViewModels;
using GameCatalog = HikariHopper.Core.GameCatalog;
using HikariHopper.Views;
using HikariHopper.Games.Gta5;
using HikariHopper.Games.Rdr2;

namespace HikariHopper.Tests;

/// <summary>Behaviour of the explorer views (ports of the QML explorer screens) on a fake game.</summary>
[Collection(ExplorerCollection.Name)]
public sealed class ExplorerViewTests : ExplorerTestBase
{
    // Title row 38 (with the menus) + tabs 36 + navigation 46 + gutter 8 + header 30 + list inset 4.
    private const double FirstRowTop = 162;
    // The entries panel: gutter 8 + folders 238 + gutter 8. Rows start 6px further in.
    private const double TableLeft = 254;
    // The grid has no list inset under its header.
    private const double GridTop = 158;
    // The folder tree's first row: below the gutter and the panel's 6px inset.
    private const double TreeTop = 134;

    private sealed record Explorer(MainWindow Window, ExplorerSession Session)
    {
        public ExplorerTabsViewModel Tabs => Session.Tabs;

        public ExplorerViewModel Bridge => Tabs.ActiveBridge;

        public T Find<T>() where T : Visual => Window.GetVisualDescendants().OfType<T>().First();
    }

    private Explorer OpenExplorer(int files = 6, int folders = 2, bool openGame = true, double width = 1360, double height = 840)
    {
        MakeGame();
        for (int index = 0; index < folders; index++)
            Directory.CreateDirectory(Path.Combine(Work, $"folder{index:00}"));
        for (int index = 0; index < files; index++)
            Write(Path.Combine(Work, $"file{index:000}.txt"), new string('x', index + 1));
        var session = new ExplorerSession();
        var window = new MainWindow { Width = width, Height = height };
        session.Attach(window);
        window.Show();
        if (openGame)
            session.Tabs.ActiveBridge.OpenGame(Work);
        Pump();
        return new Explorer(window, session);
    }

    private static void Pump() => TestWait.Settle();

    private static void Pump(int milliseconds) => TestWait.Pump(milliseconds);

    /// <summary>
    /// Slows the tabs' slides down for a test, so one caught "midway" a few milliseconds in is still
    /// midway on a busy machine; dispose to restore the app's own speed.
    /// </summary>
    private static IDisposable SlowSlides()
    {
        TimeSpan original = TabStrip.SlideDuration;
        TabStrip.SlideDuration = TimeSpan.FromMilliseconds(SlowSlideMilliseconds);
        return new Restore(() => TabStrip.SlideDuration = original);
    }

    private const int SlowSlideMilliseconds = 600;

    private sealed class Restore(Action restore) : IDisposable
    {
        public void Dispose() => restore();
    }

    private static Point Row(int index, double x = 400) => new(x, FirstRowTop + index * 26 + 13);

    private static void Click(Window window, Point point, MouseButton button = MouseButton.Left, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.MouseMove(point, modifiers);
        window.MouseDown(point, button, modifiers);
        window.MouseUp(point, button, modifiers);
        Pump();
    }

    private static void Key(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        KeyNow(window, key, modifiers);
        Pump();
    }

    /// <summary>A key pressed and handled, without drawing: for what moves at once, such as focus.</summary>
    private static void KeyNow(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        window.KeyReleaseQwerty(key, modifiers);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void StartPageShowsUntilAGameIsOpen()
    {
        Explorer ui = OpenExplorer(openGame: false);
        Assert.IsType<StartPage>(ui.Find<ExplorerScreen>().Page);
        Assert.Equal("HikariHopper — Modding Toolkit", ui.Window.Title);

        ui.Bridge.OpenGame(Work);
        Pump();

        Assert.IsType<WorkspaceView>(ui.Find<ExplorerScreen>().Page);
        Assert.Equal($"HikariHopper — {ui.Bridge.TabTitle}", ui.Window.Title);
    }

    [AvaloniaFact]
    public void A_drop_with_names_already_here_asks_whether_to_replace_them()
    {
        Explorer ui = OpenExplorer(files: 3);
        string drops = Directory.CreateDirectory(Path.Combine(Work, "..", "drops-" + Guid.NewGuid().ToString("N"))).FullName;
        string[] dropped = [.. Enumerable.Range(0, 20).Select(index => Write(Path.Combine(drops, $"file{index:000}.txt"), "new"))];

        // Three of the twenty are already here: a dialog asks, and nothing is imported until it's answered.
        Assert.True(ui.Bridge.ImportDroppedFiles(dropped));
        Pump();
        ImportConflictDialog dialog = Assert.IsType<ImportConflictDialog>(ui.Find<WorkspaceView>().ImportDialog);
        Assert.Equal("3 of the 20 items are already here.", dialog.Words.Question);
        Assert.Equal(["file000.txt", "file001.txt", "file002.txt"], dialog.Names);
        Assert.False(File.Exists(Path.Combine(Work, "file019.txt")));
        if (Environment.GetEnvironmentVariable("HH_SHOT") is { } shot)
            using (var frame = ui.Window.CaptureRenderedFrame())
                frame?.Save(shot, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());

        // Replace: all twenty go in, the three replaced, and the dialog closes.
        dialog.ReplaceButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (ui.Bridge.EntryOperationBusy && clock.ElapsedMilliseconds < 10_000)
            Pump(20);
        Pump();
        Assert.Null(ui.Find<WorkspaceView>().ImportDialog);
        Assert.Equal("new", File.ReadAllText(Path.Combine(Work, "file000.txt")));
        Assert.True(File.Exists(Path.Combine(Work, "file019.txt")));
        ui.Window.Close();
    }

    [AvaloniaFact]
    public void TheStartPageStaysPutAsTheStripComesAndGoes()
    {
        // A game's tab and a new tab's start page: the strip shows, over the start page's top.
        Explorer ui = OpenExplorer();
        TabStrip strip = ui.Find<TabStrip>();
        WorkspaceView workspace = ui.Find<WorkspaceView>();
        // A workspace starts under the strip.
        Assert.Equal(strip.TranslatePoint(new Point(0, strip.Bounds.Height), ui.Window)!.Value.Y,
            workspace.TranslatePoint(default, ui.Window)!.Value.Y, 0.5);
        ui.Tabs.NewTab();
        Pump();
        StartPage start = ui.Find<StartPage>();
        Assert.True(strip.IsVisible);
        Point Where(Visual visual) => visual.TranslatePoint(default, ui.Window)!.Value;
        Point page = Where(start), launcher = Where(start.Launcher);
        Assert.Equal(Where(strip).Y, page.Y, 0.5);

        // The game's tab closed, the start page is the window's only tab and the strip goes: nothing on it moves.
        TabStripTab game = ui.Window.GetVisualDescendants().OfType<TabStripTab>().First();
        Click(ui.Window, game.TranslatePoint(new Point(game.Bounds.Width - 14, 16), ui.Window)!.Value);
        Pump();
        Assert.Single(ui.Tabs.Tabs);
        Assert.False(strip.IsVisible);
        Assert.Same(start, ui.Find<StartPage>());
        Assert.Equal(page, Where(start));
        Assert.Equal(launcher, Where(start.Launcher));
    }

    [AvaloniaFact]
    public void ALoneLauncherKeepsItsPlaceWhileAGameLoadsAndTheStripComesWithTheGame()
    {
        Explorer ui = OpenExplorer(openGame: false);
        ExplorerScreen screen = ui.Find<ExplorerScreen>();
        StartPage start = Assert.IsType<StartPage>(screen.Page);
        Point Where() => start.TranslatePoint(default, ui.Window)!.Value;
        Point before = Where();
        using var release = new ManualResetEventSlim();
        ExplorerViewModel.GameLoader = path =>
        {
            release.Wait(TimeSpan.FromSeconds(10));
            return FakeLoadedGame(path);
        };
        ui.Bridge.OpenGameAsync(Work);
        TestWait.Until(() => ui.Bridge.GameLoading, "the game to start loading");
        Pump(300);
        // Loading, the launcher and the loading cover over it stay where they were: no strip pushes them down.
        Assert.True(ui.Find<GameLoadingView>().IsVisible);
        Assert.False(screen.StripVisible);
        Assert.False(ui.Find<TabStrip>().IsVisible);
        Assert.Equal(before, Where());
        Assert.Equal(before, ui.Find<GameLoadingView>().TranslatePoint(default, ui.Window)!.Value);
        // The game open, its tab comes with it.
        release.Set();
        Settle(ui.Bridge);
        Pump();
        Assert.True(ui.Bridge.HasWorkspace);
        Assert.True(screen.StripVisible);
        Assert.True(ui.Find<TabStrip>().IsVisible);
    }

    [AvaloniaFact]
    public void TheLauncherHasNoExplorerChromeAndListsTheGamesToOpen()
    {
        Explorer ui = OpenExplorer(openGame: false);
        ExplorerScreen screen = ui.Find<ExplorerScreen>();
        StartPage start = Assert.IsType<StartPage>(screen.Page);

        // None of the explorer: no tab strip for a lone launcher, no path bar, search, header or status.
        Assert.False(screen.StripVisible);
        Assert.False(ui.Find<TabStrip>().IsVisible);
        Assert.Empty(ui.Window.GetVisualDescendants().OfType<NavigationBar>());
        Assert.Empty(ui.Window.GetVisualDescendants().OfType<StatusBar>());
        Assert.DoesNotContain(start.GetVisualDescendants().OfType<TextBlock>(), text => text.Text is "NAME" or "No installation open");
        Assert.Equal(StartPage.AppVersion, start.FindControl<TextBlock>("VersionText")!.Text);
        // The tests run a dev build, which shows its commit rather than the last release's number.
        Assert.Matches("^dev( [0-9a-f]{8})?$", StartPage.AppVersion);

        // Nothing set up: each game gets one row that leads to Settings, GTA V's first.
        Assert.Equal(GameCatalog.Games.Select(game => (game.Id, false)),
            start.Rows.Select(row => (row.Entry.Game.Id, row.Entry.SetUp)));
        LauncherRow lone = start.Rows[0];
        Assert.Contains("Settings", string.Concat(lone.Detail.Inlines!.OfType<Avalonia.Controls.Documents.Run>().Select(run => run.Text)));
        // The title and the games, and no buttons under them: an RPF archive opens from File › Open, Settings from Edit.
        Assert.Equal(2, start.Launcher.Children.Count);
        Assert.Empty(start.Launcher.GetVisualDescendants().OfType<Hikari.ChromeToolButton>());
        // A screen reader has the row as a button it can invoke, named for where it leads.
        var peer = Avalonia.Automation.Peers.ControlAutomationPeer.CreatePeerForElement(lone);
        Assert.Equal(Avalonia.Automation.Peers.AutomationControlType.Button, peer.GetAutomationControlType());
        Assert.Equal("Set up Grand Theft Auto V in Settings", peer.GetName());
        int asked = 0;
        EventHandler count = (_, _) => asked++;
        start.SettingsRequested += count;
        Assert.IsAssignableFrom<Avalonia.Automation.Provider.IInvokeProvider>(peer).Invoke();
        start.SettingsRequested -= count;
        Assert.Equal(1, asked);
        ui.Find<MenuRow>().Settings!.Close();
        Pump(250);
        bool settings = false;
        start.SettingsRequested += (_, _) => settings = true;
        start.Focus();
        lone.Focus(NavigationMethod.Tab);
        ui.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Assert.True(settings);
        // It opens Settings as a modal over the launcher; dismiss it to carry on.
        SettingsDialog dialog = ui.Find<MenuRow>().Settings!;
        Assert.True(dialog.IsOpen);
        dialog.Close();
        Pump();

        // A configured edition is a row with its tinted V and its path, and a recent install of the
        // same game joins it under its edition's name (Legacy here); the configured one isn't repeated.
        string enhanced = MakeGame("Enhanced", "GTA5_Enhanced.exe");
        string other = MakeGame("Modded GTA");
        // And RDR2, its row named Standard, its one edition.
        string rdr2 = MakeGame("RDR2", "RDR2.exe");
        HikariHopper.Core.AppSettings.SetString(Rdr2Game.RootKey, rdr2);
        HikariHopper.Core.AppSettings.SetString(Gta5Game.EnhancedRootKey, enhanced);
        HikariHopper.Core.AppSettings.SetStringList(HikariHopper.Core.GameSettings.RecentGameRootsKey, [enhanced, other]);
        ui.Tabs.GamePathSettings.Refresh();
        Pump();
        LauncherRow[] rows = [.. start.Rows.Where(row => row.Entry.SetUp)];
        Assert.Equal([("Enhanced", enhanced), ("Legacy", other), ("Standard", rdr2)], rows.Select(row => (row.Entry.Title, row.Entry.Path)));
        Assert.Equal(Gta5Game.Enhanced, ((Views.EditionMark)rows[0].Mark).Shown.Id);
        Assert.Equal(((Avalonia.Media.ISolidColorBrush)Hikari.Theme.Selection).Color, ((Avalonia.Media.ISolidColorBrush)((Views.EditionMark)rows[0].Mark).Fill).Color);
        Assert.Equal(Gta5Game.Legacy, ((Views.EditionMark)rows[1].Mark).Shown.Id);
        Assert.Equal(Rdr2Game.Edition, ((Views.EditionMark)rows[2].Mark).Shown.Id);
        Assert.Equal(enhanced, rows[0].Detail.Text);

        // Clicking a row opens it, and the explorer and its tab strip come back.
        Click(ui.Window, rows[1].TranslatePoint(new Point(60, 20), ui.Window)!.Value);
        Settle(ui.Bridge);
        Pump();
        Assert.Equal(Path.GetFullPath(other).TrimEnd(Path.DirectorySeparatorChar), ui.Bridge.GamePath);
        Assert.IsType<WorkspaceView>(screen.Page);
        Assert.True(ui.Find<TabStrip>().IsVisible);

        // A second tab shows the launcher under the strip, which stays so the first tab is in reach.
        ui.Tabs.NewTab();
        Pump();
        Assert.IsType<StartPage>(screen.Page);
        Assert.True(ui.Find<TabStrip>().IsVisible);
        ui.Tabs.CloseTab(0);
        Pump();
        Assert.False(ui.Find<TabStrip>().IsVisible);
    }

    [AvaloniaFact]
    public void HelpOpensTheLogFolder()
    {
        Explorer ui = OpenExplorer(openGame: false);
        MenuRow menus = ui.Find<MenuRow>();
        Hikari.RetroMenuItem logs = menus.MenuFor(menus.HelpButton).Items.OfType<Hikari.RetroMenuItem>()
            .Single(item => item.Text == "Open log folder");
        string folder = Infrastructure.AppLog.Folder;
        Func<TopLevel?, DirectoryInfo, Task> open = SettingsDialog.OpenFolder;
        var opened = new List<string>();
        SettingsDialog.OpenFolder = (_, shown) => { opened.Add(shown.FullName); return Task.CompletedTask; };
        try
        {
            Infrastructure.AppLog.Folder = Path.Combine(Path.GetTempPath(), $"hh-logs-{Guid.NewGuid():N}");
            logs.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
            Pump();
            // Made if nothing has been written there yet, and shown.
            Assert.Equal([Infrastructure.AppLog.Folder], opened);
            Assert.True(Directory.Exists(Infrastructure.AppLog.Folder));
            Directory.Delete(Infrastructure.AppLog.Folder);
        }
        finally
        {
            SettingsDialog.OpenFolder = open;
            Infrastructure.AppLog.Folder = folder;
        }
    }

    [AvaloniaFact]
    public void OpenRecentShowsFileNamesAndPathsAndClearsOnlyFileHistory()
    {
        Explorer ui = OpenExplorer();
        var menus = ui.Find<MenuRow>();
        var file = menus.MenuFor(menus.FileButton);
        var recent = file.Items.OfType<Hikari.RetroMenuItem>().Single(item => item.Text == "Open recent");
        Hikari.RetroMenuItem[] Open()
        {
            menus.Toggle(menus.FileButton);
            Pump();
            Assert.True(file.IsOpen);
            recent.IsSubMenuOpen = true;
            Pump();
            return [.. recent.Items.OfType<Hikari.RetroMenuItem>()];
        }
        Assert.Equal("No recent files", Assert.Single(Open()).Text);
        menus.Toggle(menus.FileButton);
        Pump();
        new RecentFile(Work, "", "legacy", Path.Combine(Work, "common.rpf", "data", "timecycle", "w_clear.xml")).Remember();
        var items = Open();
        Assert.Equal(["w_clear.xml", "Clear history"], items.Select(item => item.Text));
        Assert.Contains(items[0].GetVisualDescendants().OfType<TextBlock>(), label => label.Text == @"GTA V Legacy  ·  common.rpf\data\timecycle");
        Click(ui.Window, items[1].TranslatePoint(new Point(48, 12), ui.Window)!.Value);
        Assert.Empty(RecentFile.Read());
        Assert.Single(ui.Tabs.RecentGames);
    }

    [AvaloniaFact]
    public void TheKeyboardReopensARecentFileInItsViewer()
    {
        Explorer ui = OpenExplorer();
        new RecentFile(Work, "", "legacy", Path.Combine(Work, "file001.txt")).Remember();
        var menus = ui.Find<MenuRow>();
        menus.Toggle(menus.FileButton);
        Pump();
        for (int i = 0; i < 4; i++)
            Key(ui.Window, PhysicalKey.ArrowDown);
        Key(ui.Window, PhysicalKey.ArrowRight);
        Key(ui.Window, PhysicalKey.Enter);
        Assert.False(menus.MenuFor(menus.FileButton).IsOpen);
        Assert.Equal("file001.txt", ui.Bridge.SelectedName);
        Assert.NotNull(ui.Session.TextViewer);
    }

    [AvaloniaFact]
    public void FileOpenGameListsTheGamesAsTheLauncherDoes()
    {
        Explorer ui = OpenExplorer(openGame: false);
        MenuRow menus = ui.Find<MenuRow>();
        Hikari.RetroMenu file = menus.MenuFor(menus.FileButton);
        void Trigger(Hikari.RetroMenuItem item) => item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        List<string> Shown(ItemsControl menu) => [.. menu.Items.Select(item => item switch
        {
            Hikari.RetroMenuSection section => "# " + section.Text,
            Hikari.RetroMenuItem entry => $"{entry.Text}|{(entry.Mark as Views.EditionMark)?.Edition}|{(entry.Dimmed ? "dim" : "")}|{entry.ShortcutText}",
            _ => "-",
        })];

        // Open game and Open, each a submenu, where the three Open items were.
        Assert.Equal(["New tab", "-", "Open game", "Open", "Open recent", "-", "Close archive or folder", "-", "Exit"],
            file.Items.Cast<Control>().Where(item => item.IsVisible).Select(item => (item as Hikari.RetroMenuItem)?.Text ?? "-"));
        Hikari.RetroMenuItem open = file.Items.OfType<Hikari.RetroMenuItem>().Single(item => item.Text == "Open");
        Assert.Equal(["Archive…|||Ctrl+Shift+O", "Folder…|||Ctrl+Shift+D"], Shown(open));

        // Nothing set up: each game's heading over one dimmed row, which goes to Settings.
        Assert.Same(menus.OpenGameItem, file.Items.OfType<Hikari.RetroMenuItem>().Single(item => item.Text == "Open game"));
        string[] remaining = [.. GameCatalog.Games.Skip(2).SelectMany(game => new[]
        {
            "# " + game.Title.ToUpperInvariant(), $"Not set up|{game.Editions[^1].Id}|dim|Settings…",
        })];
        Assert.Equal(["# GRAND THEFT AUTO V", "Not set up|legacy|dim|Settings…", "# RED DEAD REDEMPTION 2", "Not set up|rdr2|dim|Settings…", .. remaining],
            Shown(menus.OpenGameItem));
        Trigger(menus.OpenGameItem.Items.OfType<Hikari.RetroMenuItem>().First());
        Pump();
        Assert.True(menus.Settings!.IsOpen);
        menus.Settings.Close();
        Pump(250);

        // Set up, a row per install under its game, as the launcher has them; Ctrl+O on the one it opens.
        string enhanced = MakeGame("Enhanced", "GTA5_Enhanced.exe");
        string legacy = MakeGame("Modded GTA");
        string rdr2 = MakeGame("RDR2", "RDR2.exe");
        HikariHopper.Core.AppSettings.SetString(Rdr2Game.RootKey, rdr2);
        HikariHopper.Core.AppSettings.SetString(Gta5Game.EnhancedRootKey, enhanced);
        HikariHopper.Core.AppSettings.SetString(Gta5Game.LegacyRootKey, legacy);
        HikariHopper.Core.AppSettings.SetString(HikariHopper.Core.GameSettings.LastGameRootKey, legacy);
        ui.Tabs.GamePathSettings.Refresh();
        Pump();
        // RDR2's row named as the start page names it.
        string rdr2Row = HikariHopper.Core.GameCatalog.Launcher(edition => edition == Rdr2Game.Edition ? rdr2 : "", [])
            .Single(group => group.Game.Id == Rdr2Game.Id).Entries.Single().Title;
        Assert.Equal(["# GRAND THEFT AUTO V", "Enhanced|enhanced||", "Legacy|legacy||Ctrl+O", "# RED DEAD REDEMPTION 2", $"{rdr2Row}|rdr2||", .. remaining],
            Shown(menus.OpenGameItem));

        // A change while its rows are open waits until they close, so the rows under the pointer stay put.
        object firstRow = menus.OpenGameItem.Items[1]!;
        menus.OpenGameItem.IsSubMenuOpen = true;
        HikariHopper.Core.AppSettings.SetString(Rdr2Game.RootKey, "");
        ui.Tabs.GamePathSettings.Refresh();
        Pump();
        Assert.Same(firstRow, menus.OpenGameItem.Items[1]);
        menus.OpenGameItem.IsSubMenuOpen = false;
        Pump();
        Assert.Equal(["# GRAND THEFT AUTO V", "Enhanced|enhanced||", "Legacy|legacy||Ctrl+O", "# RED DEAD REDEMPTION 2", "Not set up|rdr2|dim|Settings…", .. remaining],
            Shown(menus.OpenGameItem));
        HikariHopper.Core.AppSettings.SetString(Rdr2Game.RootKey, rdr2);
        ui.Tabs.GamePathSettings.Refresh();
        Pump();

        // Choosing one opens it.
        Trigger(menus.OpenGameItem.Items.OfType<Hikari.RetroMenuItem>().First());
        Settle(ui.Bridge);
        Pump();
        Assert.Equal(Path.GetFullPath(enhanced).TrimEnd(Path.DirectorySeparatorChar), ui.Bridge.GamePath);
    }

    [AvaloniaFact]
    public void ATabsMenuDuplicatesItAndClosesTheOthersOrThoseToItsRight()
    {
        Explorer ui = OpenExplorer(openGame: false);
        foreach (string folder in new[] { "x64", "update", "mods" })
            Directory.CreateDirectory(Path.Combine(Work, folder));
        MakeGame();
        foreach (string folder in new[] { "x64", "update", "mods" })
        {
            if (folder != "x64")
                ui.Tabs.NewTab();
            ui.Bridge.OpenGame(Work);
            Settle(ui.Bridge);
            ui.Bridge.Navigate(folder);
            Settle(ui.Bridge);
        }
        ui.Tabs.ActivateTab(1);
        Pump();
        TabStrip strip = ui.Find<TabStrip>();
        List<string> Paths() => [.. ui.Tabs.Tabs.Select(tab => tab.CurrentPath)];
        List<(string, string)> Menu(int index)
        {
            TabStripTab tab = strip.TabAt(index)!;
            Point at = tab.TranslatePoint(new Point(tab.Bounds.Width / 2, tab.Bounds.Height / 2), ui.Window)!.Value;
            ui.Window.MouseMove(at);
            ui.Window.MouseDown(at, MouseButton.Right);
            ui.Window.MouseUp(at, MouseButton.Right);
            Pump(60);
            Assert.NotNull(strip.TabMenu);
            return [.. strip.TabMenu!.GetVisualDescendants().OfType<Hikari.MenuRowItem>().Select(item => (item.Text, item.Shortcut))];
        }
        void Choose(string text)
        {
            strip.TabMenu!.GetVisualDescendants().OfType<Hikari.MenuRowItem>().Single(item => item.Text == text).Trigger();
            Pump();
            Assert.Null(strip.TabMenu);
        }

        // A right click on a tab, the one shown here: Ctrl+W beside Close tab, which closes it; tabs to its right to close.
        Assert.Equal([("Duplicate tab", ""), ("Close tab", "Ctrl+W"), ("Close other tabs", ""), ("Close tabs to the right", "")], Menu(1));
        // Neither switches to the tab nor starts dragging it, one not shown either.
        Assert.Equal(1, ui.Tabs.ActiveIndex);
        Assert.False(strip.Dragging);
        Menu(0);
        Assert.Equal(1, ui.Tabs.ActiveIndex);
        strip.TabMenu!.Close();
        Pump();
        Menu(1);

        // Duplicated: a tab just after it, shown, on the same game at the same place, with no start page on the way.
        // With the start page's fade on, as in the app: a start page shown on the way would fade out over the copy.
        ExplorerScreen screen = ui.Find<ExplorerScreen>();
        GameLoadingView.FadeDuration = TimeSpan.FromMilliseconds(320);
        Hikari.Motion.ReducedOverride = false;
        try
        {
            strip.TabMenu!.GetVisualDescendants().OfType<Hikari.MenuRowItem>().Single(item => item.Text == "Duplicate tab").Trigger();
            Assert.Null(screen.Leaving);
            Assert.IsType<WorkspaceView>(screen.Page);
            Pump();
        }
        finally
        {
            GameLoadingView.FadeDuration = TimeSpan.Zero;
            Hikari.Motion.ReducedOverride = null;
        }
        Settle(ui.Bridge);
        Assert.Equal(["x64", "update", "update", "mods"], Paths());
        Assert.Equal(2, ui.Tabs.ActiveIndex);
        Assert.Equal(ui.Tabs.Tabs[1].GamePath, ui.Tabs.Tabs[2].GamePath);
        Assert.NotSame(ui.Tabs.Tabs[1], ui.Tabs.Tabs[2]);

        // The last tab has none to its right, so that row isn't there; Close tab has no key on a tab not shown.
        Assert.Equal([("Duplicate tab", ""), ("Close tab", ""), ("Close other tabs", "")], Menu(3));
        strip.TabMenu!.Close();
        Pump();

        Menu(1);
        Choose("Close tabs to the right");
        Assert.Equal(["x64", "update"], Paths());

        // Closing the others shows the one kept.
        Menu(0);
        Choose("Close other tabs");
        Assert.Equal(["x64"], Paths());
        Assert.Equal(0, ui.Tabs.ActiveIndex);
        // A lone tab has no others to close.
        Assert.Equal([("Duplicate tab", ""), ("Close tab", "Ctrl+W"), ("Reopen closed tab", "Ctrl+Shift+T")], Menu(0));
        Choose("Reopen closed tab");
        Assert.Equal(["x64", "update"], Paths());
        Assert.Equal(1, ui.Tabs.ActiveIndex);
        Key(ui.Window, PhysicalKey.T, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.Equal(["x64", "update", "mods"], Paths());
        Key(ui.Window, PhysicalKey.T, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.Equal(["x64", "update", "update", "mods"], Paths());
        Assert.Equal(2, ui.Tabs.ActiveIndex);
        Assert.DoesNotContain(("Reopen closed tab", "Ctrl+Shift+T"), Menu(2));
        Choose("Close tab");
        Assert.Equal(["x64", "update", "mods"], Paths());
    }

    [AvaloniaFact]
    public void ReopeningTheLastTabRestoresItsGameFolderAndNestedArchive()
    {
        Explorer ui = OpenExplorer();
        string folder = Path.Combine(Work, "folder00");
        SaveArchive(Path.Combine(folder, "outer.rpf"), ("inner.rpf", Archive("inner.rpf", ("deep/car.txt", "x"))));
        const string address = @"outer.rpf\inner.rpf\deep";
        Assert.True(ui.Bridge.OpenFolder(folder));
        Assert.True(ui.Bridge.GoToAddress(address));
        Key(ui.Window, PhysicalKey.W, RawInputModifiers.Control);
        Assert.False(ui.Bridge.HasWorkspace);
        Key(ui.Window, PhysicalKey.T, RawInputModifiers.Control | RawInputModifiers.Shift);
        Settle(ui.Tabs);
        Assert.Single(ui.Tabs.Tabs);
        Assert.Equal(Work, ui.Bridge.GamePath);
        Assert.Equal(folder, ui.Bridge.FolderPath);
        Assert.Equal(address, ui.Bridge.AddressText);
        Assert.Equal(["car.txt"], ListedNames(ui.Bridge));
    }

    [AvaloniaFact]
    public void ADuplicateIsWhereItsTabIsInsideAnRpfWithTheTreeAsItHasIt()
    {
        Explorer ui = OpenExplorer(openGame: false);
        MakeGame();
        Directory.CreateDirectory(Path.Combine(Work, "update", "x64"));
        SaveArchive(Path.Combine(Work, "mods", "vehicles.rpf"), ("data/levels/handling.meta", "<Item />"), ("data/carcols.meta", "<Item />"));
        string outside = SaveArchive(Path.Combine(Work, "..", "loose-" + Guid.NewGuid().ToString("N"), "props.rpf"), ("stream/props/prop.ydr", "x"));
        ExplorerViewModel source = ui.Bridge;
        source.OpenGame(Work);
        Settle(source);
        string Tree(ExplorerViewModel tab) =>
            string.Join(", ", tab.TreeModel.Select(item => (item.Selected ? "*" : "") + (item.Expanded ? "+" : "") + item.Label));
        ExplorerViewModel Duplicate()
        {
            ui.Tabs.DuplicateTab(ui.Tabs.Tabs.IndexOf(source));
            ExplorerViewModel copy = ui.Bridge;
            Settle(copy);
            Pump();
            Assert.NotSame(source, copy);
            return copy;
        }

        // A folder in an RPF, with another branch of the tree left open: the copy is in that folder of that RPF, its tree
        // as the tab's.
        source.GoToAddress(@"update\x64");
        Settle(source);
        source.GoToAddress(@"mods\vehicles.rpf\data\levels");
        Settle(source);
        Assert.Contains("+mods, +vehicles.rpf, +data, *levels", Tree(source));
        Assert.Contains("+update", Tree(source));
        ExplorerViewModel copy = Duplicate();
        Assert.Equal(@"mods\vehicles.rpf\data\levels", copy.AddressText);
        Assert.Equal(["handling.meta"], copy.EntriesModel.Select(entry => entry.Name));
        Assert.Equal(Tree(source), Tree(copy));

        // An RPF from outside the game opened in the game's tab: the copy has both, at the same folder of that RPF.
        ui.Tabs.ActivateTab(ui.Tabs.Tabs.IndexOf(source));
        SaveArchive(Path.Combine(Work, "props.rpf"), ("stream/props/other.ydr", "x"));
        source.OpenArchive(outside);
        Settle(source);
        source.GoToAddress(Path.Combine(outside, "stream", "props"));
        Settle(source);
        Assert.True(source.HasGame && source.ArchiveIsRoot);
        Assert.Equal(@"props.rpf\stream\props", source.AddressText);
        copy = Duplicate();
        Assert.True(copy.HasGame);
        Assert.Equal(source.AddressText, copy.AddressText);
        Assert.Equal(["prop.ydr"], copy.EntriesModel.Select(entry => entry.Name));

        // And opened with no game: the same RPF, at the same folder.
        ui.Tabs.ActivateTab(ui.Tabs.Tabs.IndexOf(source));
        source.CloseWorkspace();
        source.OpenArchive(outside);
        Settle(source);
        source.GoToAddress(@"props.rpf\stream\props");
        Settle(source);
        Assert.Equal(@"props.rpf\stream\props", source.AddressText);
        copy = Duplicate();
        Assert.False(copy.HasGame);
        Assert.Equal(source.AddressText, copy.AddressText);
        Assert.Equal(["prop.ydr"], copy.EntriesModel.Select(entry => entry.Name));
    }

    [AvaloniaFact]
    public void ClosingTheTabsToTheRightShowsTheOneKeptAndClosesOneLoadingLast()
    {
        Explorer ui = OpenExplorer();
        ExplorerViewModel kept = ui.Bridge;
        ui.Tabs.NewTab();
        ui.Tabs.NewTab();
        ExplorerViewModel loading = ui.Bridge;
        ui.Tabs.NewTab();
        using var release = new ManualResetEventSlim();
        Func<string, HikariHopper.Core.LoadedGame> loader = ExplorerViewModel.GameLoader;
        ExplorerViewModel.GameLoader = path =>
        {
            release.Wait(TimeSpan.FromSeconds(10));
            return loader(path);
        };
        try
        {
            loading.OpenGameAsync(Work);
            TestWait.Until(() => loading.GameLoading, "the third tab's game to start loading");
            // The last tab shown: closing those to the first's right shows the first, and none of those closing on the way.
            var shown = new List<ExplorerViewModel>();
            ui.Tabs.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ExplorerTabsViewModel.ActiveBridge))
                    shown.Add(ui.Tabs.ActiveBridge);
            };
            ui.Tabs.CloseTabsToTheRight(0);
            Pump(200);
            // The loading one waits for its game, and is closed last: the one after it goes at once.
            Assert.Equal([kept, loading], ui.Tabs.Tabs);
            Assert.Same(kept, ui.Bridge);
            Assert.All(shown, tab => Assert.Same(kept, tab));
            release.Set();
            TestWait.Until(() => ui.Tabs.Tabs.Count == 1, "the loading tab to close once its game is in");
        }
        finally
        {
            release.Set();
            ExplorerViewModel.GameLoader = loader;
            Settle(loading);
        }
    }

    [AvaloniaFact]
    public void AClosingModalShrinksAwayAsAPictureOfItself()
    {
        Explorer ui = OpenExplorer();
        MenuRow menus = ui.Find<MenuRow>();
        menus.OpenSettings();
        Pump();
        SettingsDialog settings = menus.Settings!;
        ModalOverlay overlay = settings.FindAncestorOfType<ModalOverlay>()!;
        Rect shown = settings.Bounds;
        // Slowed down, so the close caught midway is still midway on a busy machine.
        TimeSpan speed = ModalOverlay.CloseDuration;
        ModalOverlay.CloseDuration = TimeSpan.FromMilliseconds(1200);
        using var restore = new Restore(() => ModalOverlay.CloseDuration = speed);

        // Closed: the dialog is let go at once, so what it shows can go too, and a picture of it takes its place.
        settings.Close();
        Assert.Null(settings.Parent);
        Assert.False(ModalOverlay.IsOpen(ui.Window));
        Image picture = Assert.Single(overlay.Children.OfType<Image>());
        Pump(10);
        Assert.Equal(shown, picture.Bounds);
        Assert.NotNull(picture.Source);

        // It shrinks toward its centre as it fades, with the dim, and the overlay leaves once it is gone.
        Pump(500);
        Assert.InRange(picture.Opacity, 0.01, 0.99);
        Assert.InRange(overlay.Opacity, 0.01, 0.99);
        Matrix midway = picture.RenderTransform!.Value;
        Assert.InRange(midway.M11, 0.92, 0.999);
        Assert.Equal(midway.M11, midway.M22, 3);
        TestWait.Until(() => !ui.Window.GetVisualDescendants().Contains(overlay), "the closed modal to leave");
        Assert.Null(picture.Source);

        // Shown again straight after closing, it is there as before.
        menus.OpenSettings();
        settings.Close();
        menus.OpenSettings();
        Pump();
        Assert.True(settings.IsOpen);
        Assert.Equal(shown.Size, settings.Bounds.Size);
        ui.Window.Close();
    }

    [AvaloniaFact]
    public void SwitchingViewsMorphsOneIntoTheOtherWhereYouWere()
    {
        // Slowed down, so the morph caught midway is still midway on a busy machine; animated whatever Windows says.
        EntryViewMorph.Pace = 4;
        Hikari.Motion.ReducedOverride = false;
        using var restore = new Restore(TestMotion.Restore);
        Explorer ui = OpenExplorer(files: 80);
        ExplorerViewModel bridge = ui.Session.Tabs.ActiveBridge;
        WorkspaceView workspace = ui.Find<WorkspaceView>();
        EntryTable table = Assert.IsType<EntryTable>(workspace.EntriesView);
        table.ScrollViewer.Offset = new Vector(0, 30 * Hikari.Theme.RowHeight);
        Pump();

        // The grid comes in where the list was: the row with the first item you could see, at the top.
        bridge.SetViewMode("grid");
        Pump(20);
        EntryGrid grid = Assert.IsType<EntryGrid>(workspace.EntriesView);
        int columns = grid.ColumnsVisible;
        Assert.Equal(Hikari.Theme.GridContentInset + 30 / columns * Hikari.Theme.GridCellHeight, grid.ScrollViewer.Offset.Y, 1);
        // The items glide from where they were, the old list fading out beneath as a picture of itself.
        EntryGridCell[] cells = [.. grid.RealizedCells().Where(cell => cell.Item is not null)];
        Assert.Contains(cells, cell => cell.RenderTransform is { } transform && !transform.Value.IsIdentity);
        Assert.Contains(cells, cell => cell.NameText.Opacity < 1);
        Assert.Single(workspace.EntriesArea.Children.OfType<Image>());

        // Once there, nothing is left over: containers are reused as the grid scrolls.
        TestWait.Until(() => !workspace.EntriesArea.Children.OfType<Image>().Any()
            && grid.RealizedCells().All(cell => cell.RenderTransform is null && cell.Transitions is null), "the morph to end");
        Assert.All(grid.RealizedCells(), cell =>
        {
            Assert.Null(cell.RenderTransform);
            Assert.Equal(1, cell.Opacity);
            Assert.Equal(1, cell.NameText.Opacity);
            Assert.Null(cell.Transitions);
        });
        Assert.Empty(workspace.EntriesArea.Children.OfType<Image>());

        // With Windows' animation effects off, the switch is at once.
        Hikari.Motion.ReducedOverride = true;
        bridge.SetViewMode("list");
        Pump(20);
        table = Assert.IsType<EntryTable>(workspace.EntriesView);
        Assert.Empty(workspace.EntriesArea.Children.OfType<Image>());
        Assert.All(table.GetVisualDescendants().OfType<EntryRow>(), row => Assert.Null(row.RenderTransform));
        ui.Window.Close();
    }

    [AvaloniaFact]
    public void SettingsOpensAsAModalOverTheBlurredExplorer()
    {
        Explorer ui = OpenExplorer();
        MenuRow menus = ui.Find<MenuRow>();
        menus.OpenSettings();
        Pump();
        SettingsDialog settings = menus.Settings!;
        Assert.True(settings.IsOpen);
        Assert.True(ModalOverlay.IsOpen(ui.Window));
        // It's part of the main window, not a window of its own.
        Assert.Same(ui.Window, TopLevel.GetTopLevel(settings));

        // The explorer behind it blurs; the title bar stays out of the dim, but its menus are off.
        Control backdrop = ModalOverlay.BackdropOf(ui.Window)!;
        Assert.Same(ui.Window.ExplorerScreenHost, backdrop);
        Assert.Equal(ModalOverlay.BlurRadius, Assert.IsAssignableFrom<IBlurEffect>(backdrop.Effect).Radius, 1);
        ModalOverlay overlay = settings.FindAncestorOfType<ModalOverlay>()!;
        Assert.Equal(backdrop.TranslatePoint(default, ui.Window)!.Value.Y, overlay.TranslatePoint(default, ui.Window)!.Value.Y);
        Assert.False(menus.IsEnabled);
        Assert.Equal(1, overlay.Opacity, 3);

        // It is sized with the window, and follows it when the window is resized; it stays centred.
        Assert.Equal(ModalOverlay.SizeFor(settings, overlay.Bounds.Size), settings.Bounds.Size);
        Size before = settings.Bounds.Size;
        ui.Window.Width = 1700;
        ui.Window.Height = 1000;
        Pump(50);
        Assert.Equal(ModalOverlay.SizeFor(settings, overlay.Bounds.Size), settings.Bounds.Size);
        Assert.True(settings.Bounds.Width > before.Width && settings.Bounds.Height > before.Height);
        Assert.Equal(Math.Floor((overlay.Bounds.Width - settings.Bounds.Width) / 2 + 0.5), settings.Bounds.X);
        ui.Window.Width = 1360;
        ui.Window.Height = 840;
        Pump(50);

        // Esc dismisses it and undoes all of that.
        Key(ui.Window, PhysicalKey.Escape);
        Pump();
        Assert.False(settings.IsOpen);
        Assert.False(ModalOverlay.IsOpen(ui.Window));
        Assert.Equal(0, Assert.IsAssignableFrom<IBlurEffect>(backdrop.Effect).Radius, 1);
        Assert.True(menus.IsEnabled);
        Assert.DoesNotContain(overlay, ui.Window.GetVisualDescendants());

        // It opens again as it was left, and About and the shortcuts are sheets too.
        menus.OpenSettings();
        Pump(50);
        Assert.Same(settings, menus.Settings);
        Assert.True(settings.IsOpen);
        settings.Close();
        Pump();
    }

    [AvaloniaFact]
    public void AboutsChangelogOpensOverItAndEscapeComesBack()
    {
        Explorer ui = OpenExplorer();
        MenuRow menus = ui.Find<MenuRow>();
        var about = new AboutDialog();
        about.Present(menus);
        Pump();
        about.FindControl<Hikari.ChromeToolButton>("ChangelogButton")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Pump();
        ChangelogDialog changelog = about.Changelog!;
        Assert.True(changelog.IsOpen);
        Assert.True(about.IsOpen);
        Assert.Equal("CHANGELOG", changelog.Heading);
        // Every version in the file, its groups and entries shown.
        Assert.Contains(changelog.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "0.0.2");
        Assert.Contains(changelog.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "FIXED");

        // Escape closes the changelog and leaves About up.
        Key(ui.Window, PhysicalKey.Escape);
        Pump();
        Assert.False(changelog.IsOpen);
        Assert.True(about.IsOpen);
        Key(ui.Window, PhysicalKey.Escape);
        Pump();
        Assert.False(about.IsOpen);
    }

    [AvaloniaFact]
    public void AboutsLicencesOpenTheNoticesOverItAndEscapeComesBack()
    {
        Explorer ui = OpenExplorer();
        var about = new AboutDialog();
        about.Present(ui.Find<MenuRow>());
        Pump(250);
        var licences = about.FindControl<Hikari.ChromeToolButton>("LicencesButton")!;
        string folder = AboutDialog.NoticesFolder;
        Action<TopLevel?, Uri> launch = AboutDialog.Launch;
        var opened = new List<Uri>();
        AboutDialog.Launch = (_, uri) => opened.Add(uri);
        try
        {
            // The file that ships beside the app opens in the text viewer, over About.
            AboutDialog.NoticesFolder = Work;
            File.WriteAllText(Path.Combine(Work, AboutDialog.NoticesFile), "# Third-party notices\n\nCMAA2, Apache License 2.0\n");
            licences.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Pump(250);
            TextViewer notices = Assert.IsType<TextViewer>(about.Notices);
            Assert.True(notices.IsOpen);
            Assert.True(about.IsOpen);
            Assert.Empty(opened);
            Key(ui.Window, PhysicalKey.Escape);
            Pump(250);
            Assert.False(notices.IsOpen);
            Assert.Null(about.Notices);
            Assert.True(about.IsOpen);

            // A build without the file opens the repository's.
            File.Delete(Path.Combine(Work, AboutDialog.NoticesFile));
            licences.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Pump(50);
            Assert.Null(about.Notices);
            Assert.Equal([AboutDialog.NoticesPage], opened);
        }
        finally
        {
            AboutDialog.NoticesFolder = folder;
            AboutDialog.Launch = launch;
        }
        about.Close();
        Pump(250);
    }

    [AvaloniaFact]
    public async Task TheChangelogIsTheRepositorysAndIsKeptForWhenItCantBeReached()
    {
        const string repository = "# Changelog\n\n## [9.9.9] - 2030-01-01\n\n### Fixed\n\n- Read from the repository.\n";
        // The read is held until the dialog is up: one that comes back at once (its copy kept on disk at once too)
        // is shown before the constructor returns, and there would be no built-in copy to see first.
        var read = new TaskCompletionSource<string?>();
        Infrastructure.ChangelogSource.Download = _ => read.Task;
        Explorer ui = OpenExplorer();

        // At once the built-in copy (nothing was read before), then the repository's, which is kept.
        var changelog = new ChangelogDialog();
        Assert.Contains(changelog.Releases, release => release.Version == "0.0.1");
        changelog.Present(ui.Find<MenuRow>());
        read.SetResult(repository);
        await changelog.Updated;
        Pump();
        Assert.Equal(["9.9.9"], changelog.Releases.Select(release => release.Version));
        Assert.Contains(changelog.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Read from the repository.");
        Assert.Equal(repository, File.ReadAllText(Infrastructure.ChangelogSource.CachePath));
        changelog.Close();
        Pump();

        // Offline: the copy kept last time, from the start.
        Infrastructure.ChangelogSource.Forget();
        Infrastructure.ChangelogSource.Download = _ => throw new System.Net.Http.HttpRequestException("offline");
        var offline = new ChangelogDialog();
        await offline.Updated;
        Assert.Equal(["9.9.9"], offline.Releases.Select(release => release.Version));

        // Something that isn't a changelog (a proxy's page) is neither shown nor kept.
        Infrastructure.ChangelogSource.Forget();
        Infrastructure.ChangelogSource.Download = _ => Task.FromResult<string?>("<html>Sign in to continue</html>");
        var page = new ChangelogDialog();
        await page.Updated;
        Assert.Equal(["9.9.9"], page.Releases.Select(release => release.Version));
        Assert.Equal(repository, File.ReadAllText(Infrastructure.ChangelogSource.CachePath));

        // A copy older than the one the app was built with gives way to it, as after an update made offline.
        string builtIn = File.ReadAllText(Path.Combine(RepositoryRoot(), "CHANGELOG.md"));
        string old = "## [0.0.1] - 2026-11-02\n\n### Added\n\n- Old.\n";
        Assert.Same(builtIn, Infrastructure.ChangelogSource.Newer(old, builtIn));
        Assert.Same(builtIn, Infrastructure.ChangelogSource.Newer("not a changelog", builtIn));
        Assert.Same(repository, Infrastructure.ChangelogSource.Newer(repository, builtIn));
    }

    /// <summary>The repository this test file is in: the tests run from a build folder elsewhere.</summary>
    private static string RepositoryRoot([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetDirectoryName(Path.GetDirectoryName(here))!;

    [AvaloniaFact]
    public void TheChangelogScrollsWithTheWheelAnywhereOverIt()
    {
        Explorer ui = OpenExplorer();
        var changelog = new ChangelogDialog();
        changelog.Present(ui.Find<MenuRow>());
        Pump();
        ScrollViewer scroller = changelog.GetVisualDescendants().OfType<ScrollViewer>().Single();
        // Between the text and the scroll bar, where no text is: still part of the list.
        Point gap = scroller.TranslatePoint(new Point(scroller.Bounds.Width - 12 - 4, scroller.Bounds.Height / 2), ui.Window)!.Value;
        Assert.Empty(ui.Window.GetVisualsAt(gap).OfType<TextBlock>());
        ui.Window.MouseWheel(gap, new Vector(0, -1));
        TestWait.Until(() => Math.Abs(scroller.Offset.Y - SmoothScrolling.NotchDistance) < 0.05, "the changelog to glide a notch");
        changelog.Close();
        Pump();
    }

    [AvaloniaFact]
    public void TabNavigationStaysInsideTheOpenModal()
    {
        Explorer ui = OpenExplorer();
        MenuRow menus = ui.Find<MenuRow>();
        menus.OpenSettings();
        Pump();
        SettingsDialog settings = menus.Settings!;
        ModalOverlay overlay = settings.FindAncestorOfType<ModalOverlay>()!;
        bool Inside() => ui.Window.FocusManager!.GetFocusedElement() is Visual focused
            && (focused == overlay || overlay.IsVisualAncestorOf(focused));

        // Forwards past the last control and backwards past the first, focus never reaches the explorer.
        var seen = new HashSet<object>();
        for (int i = 0; i < 40; i++)
        {
            KeyNow(ui.Window, PhysicalKey.Tab);
            Assert.True(Inside(), $"Tab {i} left the modal");
            seen.Add(ui.Window.FocusManager!.GetFocusedElement()!);
        }
        for (int i = 0; i < 40; i++)
        {
            KeyNow(ui.Window, PhysicalKey.Tab, RawInputModifiers.Shift);
            Assert.True(Inside(), $"Shift+Tab {i} left the modal");
        }
        // And it does move between the sheet's controls rather than sticking on one.
        Assert.True(seen.Count > 3);

        // The title bar stays usable, so focus can land on it: a click on Maximize. Tab still comes back
        // into the modal, and Escape still closes it.
        var maximize = ui.Window.GetVisualDescendants().OfType<Hikari.WindowControlButton>().Single(button => button.Name == "MaximizeButton");
        Point onMaximize = maximize.TranslatePoint(new Point(maximize.Bounds.Width / 2, maximize.Bounds.Height / 2), ui.Window)!.Value;
        Click(ui.Window, onMaximize);
        maximize.Focus();
        Assert.False(Inside());
        Key(ui.Window, PhysicalKey.Tab);
        Assert.True(Inside(), "Tab from the title bar did not come back into the modal");
        maximize.Focus();
        Assert.False(Inside());
        Key(ui.Window, PhysicalKey.Escape);
        Pump();
        Assert.False(settings.IsOpen);
        Assert.False(ModalOverlay.IsOpen(ui.Window));
        ui.Window.WindowState = WindowState.Normal;
        Pump();
    }

    [AvaloniaFact]
    public void SettingsEditsTheGamesTheStartupAndTheUpdates()
    {
        string legacy = MakeGame("Legacy");
        HikariHopper.Core.AppSettings.SetStringList(HikariHopper.Core.GameSettings.RecentGameRootsKey, [legacy]);
        Explorer ui = OpenExplorer(openGame: false);
        MenuRow menus = ui.Find<MenuRow>();
        menus.OpenSettings();
        Pump();
        SettingsDialog settings = menus.Settings!;

        // One row per edition, in the catalogue's order, each with its own executable.
        Assert.Equal(GameCatalog.Editions.Select(edition => (edition.Title.Length > 0 ? edition.Title : edition.Game.Title, edition.Executable)),
            settings.Rows.Select(row => (row.Title, row.ExpectedExecutable)));
        GamePathRow legacyRow = settings.Rows[1];
        Assert.Equal("Not set", legacyRow.StatusMessage);

        // A folder chosen is saved and checked, and the folder button offers to change it; the clear mark forgets it.
        Assert.Equal("Choose folder…", legacyRow.BrowseLabel);
        Dialogs.Folders.Enqueue(legacy);
        legacyRow.BrowseButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Pump();
        Assert.Equal(legacy, ui.Tabs.GamePathSettings.PathFor(Gta5Game.Legacy));
        Assert.Equal("✓ GTA5.exe found", legacyRow.StatusMessage);
        Assert.Equal("Change folder…", legacyRow.BrowseLabel);
        legacyRow.ClearButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Pump();
        Assert.Equal("", ui.Tabs.GamePathSettings.PathFor(Gta5Game.Legacy));
        Assert.Equal("Not set", legacyRow.StatusMessage);

        // Each group in the rail shows its page in place of the others'.
        Assert.Equal(["Games", "Display", "Graphics", "World", "Startup", "Updates", "Cache", "Debug"], settings.Groups.Select(group => group.Label));
        Assert.Equal("Games", settings.Group);
        Assert.True(settings.GamesPage.IsVisible);
        Assert.False(settings.StartupPage.IsVisible);
        settings.WorldGroup.Choose();
        Pump();
        Assert.True(settings.WorldPage.IsVisible);
        Assert.False(settings.KeepPlacingSwitch.IsOn);
        settings.KeepPlacingSwitch.IsOn = true;
        Assert.True(new SettingsDialog(ui.Tabs).KeepPlacingSwitch.IsOn);
        settings.KeepPlacingSwitch.IsOn = false;
        Assert.False(HikariHopper.Core.WorldToolSettings.KeepPlacing);
        settings.StartupGroup.Choose();
        Pump();
        Assert.Equal("Startup", settings.Group);
        Assert.True(settings.StartupGroup.Selected);
        Assert.False(settings.WorldPage.IsVisible);
        Assert.False(settings.GamesGroup.Selected);
        Assert.False(settings.GamesPage.IsVisible);
        Assert.True(settings.StartupPage.IsVisible);

        // The keyboard reaches the groups too: Enter or Space chooses the focused one.
        Assert.True(settings.UpdatesGroup.Focusable);
        settings.UpdatesGroup.Focus(NavigationMethod.Tab);
        Key(ui.Window, PhysicalKey.Enter);
        Assert.Equal("Updates", settings.Group);
        settings.GamesGroup.Focus(NavigationMethod.Tab);
        Key(ui.Window, PhysicalKey.Space);
        Assert.Equal("Games", settings.Group);
        settings.StartupGroup.Choose();
        Pump();

        // Reopening the last game is on until it is turned off, and then nothing reopens.
        HikariHopper.Core.AppSettings.SetString(HikariHopper.Core.GameSettings.LastGameRootKey, legacy);
        Assert.True(settings.OpenLastGame.IsOn);
        settings.OpenLastGame.IsOn = false;
        Assert.False(HikariHopper.Core.GameSettings.OpenLastGameOnStartup);
        Assert.Equal("", HikariHopper.Core.GameSettings.GameRootToRestore());
        ui.Bridge.RestoreLastGame();
        Assert.False(ui.Bridge.HasWorkspace);
        settings.OpenLastGame.IsOn = true;
        Assert.Equal(legacy, HikariHopper.Core.GameSettings.GameRootToRestore());

        // The recents the launcher shows can be cleared.
        Assert.Equal("1 game", settings.RecentRow.Detail);
        settings.ClearRecents.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Pump();
        Assert.Empty(ui.Tabs.RecentGames);
        Assert.Equal("None", settings.RecentRow.Detail);
        Assert.False(settings.ClearRecents.IsEnabled);

        // Updates: the version, the check at startup, and Check now.
        settings.UpdatesGroup.Choose();
        Pump();
        Assert.True(settings.UpdatesPage.IsVisible);
        Assert.False(settings.StartupPage.IsVisible);
        Assert.Equal($"HikariHopper {StartPage.AppVersion}", settings.VersionRow.Title);
        Assert.True(settings.CheckNow.IsEnabled);
        Assert.True(settings.CheckForUpdates.IsOn);
        settings.CheckForUpdates.IsOn = false;
        Assert.False(Infrastructure.Updates.CheckOnStartup);
        settings.CheckForUpdates.IsOn = true;
        Assert.True(Infrastructure.Updates.CheckOnStartup);
        settings.Close();
        Pump();

        // Settings reopens on the group it was left at, up to date: the check at startup turned off elsewhere shows off.
        Infrastructure.Updates.CheckOnStartup = false;
        menus.OpenSettings();
        Pump();
        Assert.Equal("Updates", settings.Group);
        Assert.False(settings.CheckForUpdates.IsOn);
        Infrastructure.Updates.CheckOnStartup = true;
        settings.Close();
        Pump();
    }

    [AvaloniaFact]
    public void ClosingAWorkspaceReleasesItsViews()
    {
        Explorer ui = OpenExplorer();
        var workspace = Assert.IsType<WorkspaceView>(ui.Find<ExplorerScreen>().Page);
        StatusBar status = ui.Find<StatusBar>();

        ui.Bridge.CloseWorkspace();
        Pump();

        // The discarded page lets go of the bridge, so the bridge's subscribers do not keep it alive.
        Assert.IsType<StartPage>(ui.Find<ExplorerScreen>().Page);
        Assert.Null(workspace.DataContext);
        Assert.Null(status.DataContext);
    }

    [AvaloniaFact]
    public void HighlightsStopShortOfTheScrollbar()
    {
        // Enough folders for both the tree and the list to scroll. The tree highlights the folder you are
        // in, so go into one with enough folders of its own.
        Explorer ui = OpenExplorer(folders: 40);
        for (int index = 0; index < 40; index++)
            Directory.CreateDirectory(Path.Combine(Work, "folder00", $"sub{index:00}"));
        ui.Bridge.Refresh();
        Pump();
        ui.Bridge.Navigate("folder00");
        Pump();
        Click(ui.Window, Row(0));
        FolderRow selected = ui.Window.GetVisualDescendants().OfType<FolderRow>().Single(row => row.IsSelected);
        int treeRow = (int)selected.TranslatePoint(new Point(0, 13), ui.Window)!.Value.Y;
        using var frame = ui.Window.CaptureRenderedFrame()!;

        // The 12px scrollbar lane at each panel's right edge, beside the thumb: a highlighted row
        // shows there exactly what a plain row does.
        Assert.Equal(Hikari.Theme.Selection.Color, Pixel(frame, 1336, (int)Row(0).Y));
        Assert.Equal(Pixel(frame, 1342, (int)Row(2).Y), Pixel(frame, 1342, (int)Row(0).Y));
        Assert.Equal(Pixel(frame, 236, treeRow + 3 * 26), Pixel(frame, 236, treeRow));
    }

    [AvaloniaFact]
    public void HiddenFoldersKeepTheirWidthAcrossTabs()
    {
        Explorer ui = OpenExplorer();
        ui.Tabs.NewTab();
        ui.Bridge.OpenGame(Work);
        Pump();
        ui.Bridge.SetFoldersVisible(false);
        Pump();
        ExplorerViewModel second = ui.Bridge;

        // Both tabs hide their folders; switching between them must not save the collapsed width.
        ui.Tabs.ActivateTab(0);
        ui.Bridge.SetFoldersVisible(false);
        Pump();
        ui.Tabs.ActivateTab(1);
        Pump();
        Assert.Same(second, ui.Bridge);
        ui.Bridge.SetFoldersVisible(true);
        Pump();

        Assert.Equal(238, ui.Find<FolderPanel>().Bounds.Width);
    }

    [AvaloniaFact]
    public void ClickCtrlClickAndShiftClickSelect()
    {
        Explorer ui = OpenExplorer();
        Click(ui.Window, Row(2));
        Assert.Equal(2, ui.Bridge.SelectedIndex);
        Assert.Equal(1, ui.Bridge.SelectionCount);

        Click(ui.Window, Row(4), modifiers: RawInputModifiers.Control);
        Assert.Equal(2, ui.Bridge.SelectionCount);

        Click(ui.Window, Row(6), modifiers: RawInputModifiers.Shift);
        Assert.Equal([4, 5, 6], ui.Bridge.EntriesModel.Select((item, index) => (item, index)).Where(pair => pair.item.Selected).Select(pair => pair.index));
    }

    [AvaloniaFact]
    public void ClickOnASelectedEntryCollapsesTheSelectionOnRelease()
    {
        Explorer ui = OpenExplorer();
        ui.Bridge.SelectAllEntries();
        Pump();
        ui.Window.MouseMove(Row(3));
        ui.Window.MouseDown(Row(3), MouseButton.Left);
        Pump();
        // Still the whole selection while the button is down, so it can be dragged out.
        Assert.Equal(ui.Bridge.EntriesModel.Count, ui.Bridge.SelectionCount);
        ui.Window.MouseUp(Row(3), MouseButton.Left);
        Pump();
        Assert.Equal(1, ui.Bridge.SelectionCount);
        Assert.Equal(3, ui.Bridge.SelectedIndex);
    }

    [AvaloniaFact]
    public void ClickingTheTreeToggleExpandsAndCollapsesAFolder()
    {
        Explorer ui = OpenExplorer();
        Directory.CreateDirectory(Path.Combine(Work, "folder00", "child"));
        ui.Bridge.Refresh();
        Pump();
        TreeItem folder = ui.Bridge.TreeModel.First(item => item.Label == "folder00");
        Assert.True(folder.HasChildren);
        Assert.False(folder.Expanded);
        FolderRow row = ui.Window.GetVisualDescendants().OfType<FolderRow>().First(candidate => candidate.Item == folder);
        // The chevron sits in the 16px toggle cell at 4 + depth × 16.
        Point toggle = row.TranslatePoint(new Point(4 + folder.Depth * 16 + 8, row.Bounds.Height / 2), ui.Window)!.Value;
        Click(ui.Window, toggle);
        Assert.True(ui.Bridge.TreeModel.First(item => item.Label == "folder00").Expanded);
        Assert.Contains(ui.Bridge.TreeModel, item => item.Label == "child");
        // A quick second click on the chevron collapses it again; the toggle has no double-click.
        Click(ui.Window, toggle);
        Assert.False(ui.Bridge.TreeModel.First(item => item.Label == "folder00").Expanded);
        Assert.DoesNotContain(ui.Bridge.TreeModel, item => item.Label == "child");
    }

    [AvaloniaFact]
    public void LongTreeLabelsElideInsideTheirHighlight()
    {
        Explorer ui = OpenExplorer(folders: 40);
        const string name = "a folder whose name is far too long for the tree";
        Directory.CreateDirectory(Path.Combine(Work, name));
        ui.Bridge.Refresh();
        Pump();
        ui.Bridge.FocusTreePath(name);
        Pump();
        FolderPanel panel = ui.Find<FolderPanel>();
        FolderRow row = ui.Window.GetVisualDescendants().OfType<FolderRow>().First(candidate => candidate.Item?.Label == name);
        Assert.Equal(0, row.Item!.Depth); // The tree starts inside the root.
        Assert.True(panel.ScrollbarOverlap > 0);

        // The label ends 8px inside the highlight, which stops at the scrollbar, and elides there.
        double highlightRight = row.Bounds.Width - panel.ScrollbarOverlap;
        Assert.Equal(highlightRight - 8, row.Label.Bounds.Right, 3);
        Assert.True(row.Label.TextLayout.TextLines[0].HasCollapsed);
    }

    [AvaloniaFact]
    public void BackToBackDoubleClicksOpenNestedFolders()
    {
        // Avalonia keeps counting presses (3, 4, …) while they stay close in time and place; like
        // Windows, every second press of the sequence is a double-click.
        Explorer ui = OpenExplorer();
        Directory.CreateDirectory(Path.Combine(Work, "folder00", "inner"));
        ui.Bridge.Refresh();
        Pump();
        Point point = Row(0, TableLeft + 40);
        ui.Window.MouseMove(point);
        for (int press = 0; press < 4; press++)
        {
            ui.Window.MouseDown(point, MouseButton.Left);
            Pump();
            ui.Window.MouseUp(point, MouseButton.Left);
            Pump();
            // The first double-click opens the folder; the next, the one inside it.
            if (press == 1)
                Assert.Equal("folder00", ui.Bridge.CurrentPath);
        }
        Assert.Equal("folder00/inner", ui.Bridge.CurrentPath);
    }

    [AvaloniaFact]
    public void BackgroundClickClearsAndDragDrawsAMarquee()
    {
        // Ten files, the game executable and two folders: thirteen rows; the panel below them is background.
        Explorer ui = OpenExplorer(files: 10);
        EntryTable table = ui.Find<EntryTable>();
        ui.Bridge.SelectEntry(0);
        double background = Row(14).Y;

        Click(ui.Window, new Point(500, background));
        Assert.Equal(0, ui.Bridge.SelectionCount);

        // The panel's inset beside the rows is background too.
        ui.Bridge.SelectEntry(0);
        Click(ui.Window, new Point(TableLeft + 3, Row(1).Y));
        Assert.Equal(0, ui.Bridge.SelectionCount);

        // A drag that starts below the rows selects the rows the band crosses.
        ui.Window.MouseMove(new Point(500, background));
        ui.Window.MouseDown(new Point(500, background), MouseButton.Left);
        ui.Window.MouseMove(new Point(503, background - 3), RawInputModifiers.LeftMouseButton);
        Pump();
        Assert.False(table.MarqueeActive);
        ui.Window.MouseMove(new Point(700, Row(8).Y), RawInputModifiers.LeftMouseButton);
        Pump();
        Assert.True(table.MarqueeActive);
        Assert.True(table.MarqueeVisual.IsVisible);
        Assert.Equal(5, ui.Bridge.SelectionCount);
        ui.Window.MouseUp(new Point(700, Row(8).Y), MouseButton.Left);
        Pump();
        Assert.False(table.MarqueeVisual.IsVisible);
        Assert.Equal([8, 9, 10, 11, 12], ui.Bridge.EntriesModel.Select((item, index) => (item, index)).Where(pair => pair.item.Selected).Select(pair => pair.index));
    }

    [AvaloniaFact]
    public void ADragFromARowPastItsNameDrawsABoxASelectedRowDragsAndAltDrawsABoxFromTheName()
    {
        Explorer ui = OpenExplorer(files: 10);
        EntryTable table = ui.Find<EntryTable>();
        double type = TableLeft + table.Bounds.Width - 200;
        double name = TableLeft + 60;
        int[] Selected() => [.. ui.Bridge.EntriesModel.Select((item, index) => (item, index)).Where(pair => pair.item.Selected).Select(pair => pair.index)];

        // Past the name, a click still selects the row and Ctrl adds it.
        Click(ui.Window, Row(2, type));
        Click(ui.Window, Row(4, type), modifiers: RawInputModifiers.Control);
        Assert.Equal([2, 4], Selected());

        // A drag from there on an unselected row draws a box over the rows it crosses, the pressed one included.
        ui.Window.MouseMove(Row(3, type));
        ui.Window.MouseDown(Row(3, type), MouseButton.Left);
        ui.Window.MouseMove(Row(6, type + 40), RawInputModifiers.LeftMouseButton);
        Pump();
        Assert.True(table.MarqueeActive);
        Assert.Equal([3, 4, 5, 6], Selected());
        ui.Window.MouseUp(Row(6, type + 40), MouseButton.Left);
        Pump();
        Assert.False(table.MarqueeVisual.IsVisible);
        Assert.Equal([3, 4, 5, 6], Selected());

        // A selected row is taken from anywhere on it: the drag carries the selection out.
        ui.Window.MouseMove(Row(5, type));
        ui.Window.MouseDown(Row(5, type), MouseButton.Left);
        ui.Window.MouseMove(Row(8, type + 40), RawInputModifiers.LeftMouseButton);
        Pump();
        Assert.False(table.MarqueeActive);
        Assert.Equal([3, 4, 5, 6], Selected());
        Assert.Equal("Dragging 4 items as copies", ui.Bridge.Status);
        ui.Window.MouseUp(Row(8, type + 40), MouseButton.Left);
        Pump();

        // From the name it takes the file, as before.
        ui.Window.MouseMove(Row(8, name));
        ui.Window.MouseDown(Row(8, name), MouseButton.Left);
        ui.Window.MouseMove(Row(10, name + 40), RawInputModifiers.LeftMouseButton);
        Pump();
        Assert.False(table.MarqueeActive);
        Assert.Equal([8], Selected());
        ui.Window.MouseUp(Row(10, name + 40), MouseButton.Left);
        Pump();

        // With Alt held, a drag from the name draws a box too.
        ui.Window.MouseMove(Row(3, name), RawInputModifiers.Alt);
        ui.Window.MouseDown(Row(3, name), MouseButton.Left, RawInputModifiers.Alt);
        ui.Window.MouseMove(Row(7, name + 40), RawInputModifiers.LeftMouseButton | RawInputModifiers.Alt);
        Pump();
        Assert.True(table.MarqueeActive);
        Assert.Equal([3, 4, 5, 6, 7], Selected());
        ui.Window.MouseUp(Row(7, name + 40), MouseButton.Left, RawInputModifiers.Alt);
        Pump();
        Assert.Equal([3, 4, 5, 6, 7], Selected());
    }

    [AvaloniaFact]
    public void ArrowKeysMoveAndShiftExtendTheSelection()
    {
        Explorer ui = OpenExplorer();
        Click(ui.Window, Row(1));
        Key(ui.Window, PhysicalKey.ArrowDown);
        Assert.Equal(2, ui.Bridge.SelectedIndex);
        Key(ui.Window, PhysicalKey.ArrowDown, RawInputModifiers.Shift);
        Key(ui.Window, PhysicalKey.ArrowDown, RawInputModifiers.Shift);
        Assert.Equal(4, ui.Bridge.SelectedIndex);
        Assert.Equal(3, ui.Bridge.SelectionCount);
        Key(ui.Window, PhysicalKey.ArrowUp);
        Assert.Equal(1, ui.Bridge.SelectionCount);
        Assert.Equal(3, ui.Bridge.SelectedIndex);
        Key(ui.Window, PhysicalKey.A, RawInputModifiers.Control);
        Assert.Equal(ui.Bridge.EntriesModel.Count, ui.Bridge.SelectionCount);
    }

    [AvaloniaFact]
    public void KeysDoNothingUntilTheListHasFocus()
    {
        Explorer ui = OpenExplorer();
        Key(ui.Window, PhysicalKey.ArrowDown);
        Assert.Equal(-1, ui.Bridge.SelectedIndex);
    }

    [AvaloniaFact]
    public void EnterOpensTheCurrentFolder()
    {
        Explorer ui = OpenExplorer();
        Click(ui.Window, Row(1));
        Key(ui.Window, PhysicalKey.Enter);
        Assert.Equal("folder01", ui.Bridge.CurrentPath);
    }

    [AvaloniaFact]
    public void HeaderClicksSortAndReverse()
    {
        Explorer ui = OpenExplorer(files: 3);
        EntryTable table = ui.Find<EntryTable>();
        Point size = new(TableLeft + 16 + table.NameWidth + 200 + 60, 143);
        // The first click on SIZE lists the largest files first; the second, the smallest.
        Click(ui.Window, size);
        Assert.Equal("size", ui.Bridge.SortColumn);
        Assert.False(ui.Bridge.SortAscending);
        Assert.Equal("file000.txt", ui.Bridge.EntriesModel[^1].Name);
        Click(ui.Window, size);
        Assert.True(ui.Bridge.SortAscending);
        Assert.NotEqual("file000.txt", ui.Bridge.EntriesModel[^1].Name);
        Click(ui.Window, new Point(TableLeft + 40, 143));
        Assert.Equal("name", ui.Bridge.SortColumn);
    }

    [AvaloniaFact]
    public void RightPressOpensTheContextMenuOnTheEntry()
    {
        Explorer ui = OpenExplorer();
        WorkspaceView workspace = ui.Find<WorkspaceView>();
        ui.Window.MouseMove(Row(3));
        ui.Window.MouseDown(Row(3), MouseButton.Right);
        Pump(30);
        Assert.True(workspace.EntryContextMenu.IsOpen, "open on press");
        ui.Window.MouseUp(Row(3), MouseButton.Right);
        Pump();
        // The release over the menu that just appeared neither closes it nor triggers an item.
        Assert.True(workspace.EntryContextMenu.IsOpen, "open after release");
        // It is laid out where the press was, in the window's overlay.
        Assert.True(workspace.EntryContextMenu.Bounds.Width >= 230);
        Assert.Equal(Row(3), workspace.EntryContextMenu.TranslatePoint(default, ui.Window));
        Assert.Equal(3, ui.Bridge.SelectedIndex);
        Assert.Equal(".", ui.Bridge.CurrentPath);
    }

    [AvaloniaFact]
    public void TogglingBookmarksKeepsTheFolderTreeWhereItWasScrolled()
    {
        Explorer ui = OpenExplorer(folders: 80);
        var panel = ui.Find<FolderPanel>();
        ui.Bridge.Navigate("folder00");
        ui.Bridge.ToggleBookmark(ui.Bridge.AddressText);
        Pump();
        Assert.Equal(0, panel.CurrentIndex);

        // Scroll away from the current folder without navigating to a different one.
        panel.Scroller.Offset = new Vector(0, 735);
        Pump();
        double offset = panel.Scroller.Offset.Y;
        Assert.True(offset > 0);
        var toggle = panel.BookmarksToggle.TranslatePoint(new Point(10, 12), ui.Window)!.Value;
        Click(ui.Window, toggle);
        Assert.False(panel.BookmarkScroll.IsVisible);
        Assert.Equal(offset, panel.Scroller.Offset.Y);
        Click(ui.Window, toggle);
        Assert.True(panel.BookmarkScroll.IsVisible);
        Assert.Equal(offset, panel.Scroller.Offset.Y);
    }

    [AvaloniaFact]
    public void BookmarksToggleRenameAndOpenAcrossTabs()
    {
        Explorer ui = OpenExplorer();
        var model = ui.Bridge;
        var panel = ui.Find<FolderPanel>();
        var button = ui.Find<NavigationBar>().BookmarkButton;
        Point At(Control control) => control.TranslatePoint(new Point(10, 12), ui.Window)!.Value;
        Border Bookmark() => panel.BookmarkList.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("bookmark"));
        Assert.False(panel.BookmarkGroup.IsVisible);
        Assert.False(button.IsEnabled);
        model.Navigate("folder00");
        Pump();
        Key(ui.Window, PhysicalKey.D, RawInputModifiers.Control);
        Assert.Equal("bookmark-filled", button.IconKind);
        Assert.True(panel.BookmarkGroup.IsVisible);
        Assert.Equal("folder00", Assert.Single(model.Bookmarks).Address);
        Click(ui.Window, At(panel.BookmarksToggle));
        Assert.False(panel.BookmarkScroll.IsVisible);
        Click(ui.Window, At(panel.BookmarksToggle));
        model.Navigate("folder01");
        Pump();
        Assert.Equal("bookmark", button.IconKind);
        var row = Bookmark();
        var rightEdge = row.TranslatePoint(new Point(row.Bounds.Width - 10, 12), ui.Window)!.Value;
        ui.Window.MouseMove(rightEdge);
        Pump();
        Assert.Empty(row.GetVisualDescendants().OfType<Button>());
        Click(ui.Window, rightEdge, MouseButton.Right);
        var menu = Assert.IsType<Hikari.RetroMenu>(panel.LocationMenu);
        var rename = menu.Items.OfType<Hikari.RetroMenuItem>().Single(item => item.Text.StartsWith("Rename"));
        rename.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Pump();
        var field = Assert.Single(panel.BookmarkList.GetVisualDescendants().OfType<Hikari.FlatTextField>());
        field.Text = "Quick access";
        Key(ui.Window, PhysicalKey.Enter);
        Assert.Equal("Quick access", Assert.Single(model.Bookmarks).Label);
        Assert.True(Directory.Exists(Path.Combine(Work, "folder00")));
        Bookmark().Focus();
        Key(ui.Window, PhysicalKey.F10, RawInputModifiers.Shift);
        Assert.True(panel.LocationMenu?.IsOpen);
        Key(ui.Window, PhysicalKey.Escape);
        Assert.Null(panel.LocationMenu);
        Bookmark().Focus();
        Key(ui.Window, PhysicalKey.F2);
        field = Assert.Single(panel.BookmarkList.GetVisualDescendants().OfType<Hikari.FlatTextField>());
        field.Text = "Cancel this";
        Key(ui.Window, PhysicalKey.Escape);
        Assert.Equal("Quick access", Assert.Single(model.Bookmarks).Label);
        Assert.DoesNotContain(panel.BookmarkList.GetVisualDescendants(), v => v is Hikari.FlatTextField);
        Click(ui.Window, At(Bookmark()), MouseButton.Middle);
        Assert.Equal(2, ui.Tabs.Tabs.Count);
        Assert.Equal("folder01", model.CurrentPath);
        Assert.Equal("folder00", ui.Bridge.CurrentPath);
        Click(ui.Window, At(ui.Find<NavigationBar>().BookmarkButton));
        Assert.Empty(ui.Bridge.Bookmarks);
        Assert.Empty(model.Bookmarks);
        Assert.False(ui.Find<FolderPanel>().BookmarkGroup.IsVisible);
    }

    [AvaloniaFact]
    public void GoOnlyListsNavigationCommandsEvenWithBookmarks()
    {
        Explorer ui = OpenExplorer();
        ui.Bridge.ToggleBookmark("folder01");
        ui.Bridge.SetFoldersVisible(false);
        Pump();
        var menus = ui.Find<MenuRow>();
        menus.Toggle(menus.GoButton);
        Pump();
        var go = menus.MenuFor(menus.GoButton);
        Assert.Equal(["Back", "Forward", "Up one level"], go.Items.OfType<Hikari.RetroMenuItem>().Select(item => item.Text));
        go.Close();
        Assert.Equal("folder01", Assert.Single(ui.Bridge.Bookmarks).Address);
    }

    [AvaloniaFact]
    public void TheContextMenuFitsWhatWasRightClicked()
    {
        Write(Path.Combine(Work, "tool.exe"), "MZ");
        Explorer ui = OpenExplorer();
        ExplorerContextMenu menu = ui.Find<WorkspaceView>().EntryContextMenu;
        int Row(string name) => Enumerable.Range(0, ui.Bridge.EntriesModel.Count).Single(row => ui.Bridge.EntriesModel[row].Name == name);
        string[] Shown()
        {
            menu.Refresh();
            return [.. menu.Items.OfType<Hikari.RetroMenuItem>().Where(item => item.IsVisible).Select(item => item.IsEnabled ? item.Text : $"({item.Text})")];
        }

        // An item: what you can do with it, and nothing about making something new.
        ui.Bridge.SelectEntry(Row("folder00"));
        Assert.Equal(["Open", "Open in new tab", "Bookmark this location", "Copy", "Copy name", "Copy path", "Show in Explorer", "Rename…", "Extract…", "Delete", "Properties"], Shown());
        Assert.False(menu.ForFolder);
        ui.Bridge.SelectEntry(Row("file000.txt"));
        Assert.Equal(["Open", "Copy", "Copy name", "Copy path", "Show in Explorer", "Rename…", "Extract…", "Delete", "Properties"], Shown());
        // A file the app can't open: Open is there but off.
        ui.Bridge.SelectEntry(Row("tool.exe"));
        Assert.Equal(["(Open)", "Copy", "Copy name", "Copy path", "Show in Explorer", "Rename…", "Extract…", "Delete", "Properties"], Shown());

        // Several items: no Open, and copying and deleting say how many.
        ui.Bridge.SelectEntry(Row("file000.txt"));
        ui.Bridge.SelectEntry(Row("file001.txt"), KeyModifiers.Control);
        Assert.Equal(["Copy", "Copy names", "Copy paths", "Extract…", "Delete 2 items"], Shown());

        // Empty space: the folder's own menu.
        ui.Bridge.ClearEntrySelection();
        Assert.Equal(["New", "(Paste)", "Open in Explorer", "Refresh"], Shown());
        Assert.True(menu.ForFolder);

        // A right-click on empty space clears the selection and opens that one.
        ui.Bridge.SelectEntry(1);
        Click(ui.Window, new Point(1300, 700), MouseButton.Right);
        Assert.Equal(0, ui.Bridge.SelectionCount);
        Assert.True(menu.IsOpen);
        Assert.True(menu.ForFolder);
        Assert.True(menu.NewEntryMenu.IsVisible);
        Assert.False(menu.DeleteMenuItem.IsVisible);
        menu.Close();
    }

    [AvaloniaFact]
    public void DeleteKeyAsksForConfirmationAndEscapeCancels()
    {
        Explorer ui = OpenExplorer();
        Click(ui.Window, Row(3));
        Key(ui.Window, PhysicalKey.Delete);
        WorkspaceView workspace = ui.Find<WorkspaceView>();
        DeleteEntriesDialog dialog = Assert.IsType<DeleteEntriesDialog>(workspace.DeleteDialog);
        Assert.Equal($"Delete “{ui.Bridge.SelectedName}”?", dialog.Words.Question);
        Assert.Equal("It is moved to the Recycle Bin.", dialog.Words.Detail);
        Assert.True(ModalOverlay.IsOpen(ui.Window));
        // Its own buttons, in place of the sheets' Close.
        Assert.Equal(["Cancel", "Delete"], dialog.GetVisualDescendants().OfType<ChromeToolButton>().Where(button => button.IsEffectivelyVisible && button.Text.Length > 0).Select(button => button.Text));

        // The modal blocks the window's shortcuts.
        int tabs = ui.Tabs.Tabs.Count;
        Key(ui.Window, PhysicalKey.T, RawInputModifiers.Control);
        Assert.Equal(tabs, ui.Tabs.Tabs.Count);

        Key(ui.Window, PhysicalKey.Escape);
        Assert.False(ModalOverlay.IsOpen(ui.Window));
        Assert.True(File.Exists(Path.Combine(Work, ui.Bridge.SelectedName)));
    }

    [AvaloniaFact]
    public void CreateDialogValidatesAndCreatesAFolder()
    {
        Explorer ui = OpenExplorer();
        WorkspaceView workspace = ui.Find<WorkspaceView>();
        workspace.OpenCreateDialog("folder", "New folder", "");
        Pump();
        ExplorerCreateDialog dialog = Assert.IsType<ExplorerCreateDialog>(workspace.CreateDialog);
        Assert.Equal("NEW FOLDER", dialog.Heading);
        // As tall as what it holds, a name and no more, and its edge.
        Size plain = dialog.Bounds.Size;
        Assert.Equal(new Size(Hikari.Theme.DialogWidth, Hikari.Theme.SheetHeaderHeight + 16 + Hikari.Theme.ButtonHeight + 16 + Hikari.Theme.DialogFooterHeight + 2), plain);
        Assert.Equal("New folder", dialog.Field.SelectedText);

        dialog.Field.Text = "bad:name";
        Pump();
        Assert.NotEqual("", dialog.NameError);
        // What's wrong goes under the name, and the dialog grows by it.
        Assert.InRange(dialog.Bounds.Height - plain.Height, 15, 40);

        dialog.Field.Text = "made";
        Pump();
        Assert.Equal("", dialog.NameError);
        Assert.Equal(plain, dialog.Bounds.Size);
        Assert.True(dialog.Field.IsFocused, "name field focused");
        Key(ui.Window, PhysicalKey.Enter);
        Assert.False(ModalOverlay.IsOpen(ui.Window), ui.Bridge.Status);
        Settle(ui.Bridge);
        Pump();
        Assert.True(Directory.Exists(Path.Combine(Work, "made")), ui.Bridge.Status);
    }

    [AvaloniaFact]
    public void TheRootIsTheTabNotARowOrACrumb()
    {
        Explorer ui = OpenExplorer();
        NavigationBar navigation = ui.Find<NavigationBar>();
        string game = Path.GetFileName(Work);
        string[] Crumbs() => [.. navigation.Segments.GetVisualDescendants().OfType<NavigationSegment>()
            .Where(segment => segment != navigation.OverflowSegment).Select(segment => segment.Label)];

        // At the root: the tab says Home, the tree starts inside it with nothing focused, and the path bar
        // names it beside the home mark, with no crumbs after it.
        Assert.Equal("Home", ui.Bridge.TabTitle);
        Assert.DoesNotContain(ui.Bridge.TreeModel, item => item.Label == game);
        Assert.All(ui.Bridge.TreeModel, item => Assert.False(item.Selected));
        Assert.Equal(-1, ui.Bridge.TreeFocusIndex);
        Assert.True(navigation.RootSegment.IsVisible);
        Assert.Equal("Home", navigation.RootSegment.Label);
        Assert.Empty(Crumbs());

        // In a folder: the tab names it, and the path starts with the home mark alone, which goes back.
        ui.Bridge.Navigate("folder00");
        Pump();
        Assert.Equal("folder00", ui.Bridge.TabTitle);
        Assert.Equal("folder00", ui.Tabs.Tabs[0].TabTitle);
        Assert.True(navigation.RootSegment.IsVisible);
        Assert.Equal("", navigation.RootSegment.Label);
        Assert.Equal("Home", Avalonia.Automation.AutomationProperties.GetName(navigation.RootSegment));
        Assert.Equal(["folder00"], Crumbs());
        Point home = navigation.RootSegment.TranslatePoint(new Point(navigation.RootSegment.Bounds.Width / 2, 12), ui.Window)!.Value;
        Click(ui.Window, home);
        Assert.Equal(".", ui.Bridge.CurrentPath);
        Assert.Equal("Home", ui.Bridge.TabTitle);
        Assert.Equal("Home", navigation.RootSegment.Label);
    }

    [AvaloniaFact]
    public void ALongPathFoldsItsLeadingFoldersAndStaysClearOfTheRefreshButton()
    {
        Explorer ui = OpenExplorer(width: 900);
        string[] path = ["x64", "levels", "gta5", "interiors", "dlc_int_01_m23_1", "stream", "props_and_their_textures"];
        Directory.CreateDirectory(Path.Combine([Work, .. path]));
        ui.Bridge.Navigate(string.Join('/', path));
        Pump();
        NavigationBar navigation = ui.Find<NavigationBar>();
        var bookmark = navigation.BookmarkButton;
        double Right(Control control) => control.TranslatePoint(new Point(control.Bounds.Width, 0), navigation)!.Value.X;
        double Left(Control control) => control.TranslatePoint(default, navigation)!.Value.X;

        int hidden = navigation.Segments.HiddenCount;
        Assert.InRange(hidden, 1, path.Length - 1);
        NavigationSegment[] crumbs = [.. navigation.Segments.GetVisualDescendants().OfType<NavigationSegment>()
            .Where(segment => segment != navigation.OverflowSegment)];
        // The current folder shows whole, and everything shown ends before the bookmark button.
        NavigationSegment current = crumbs[^1];
        Assert.Equal("props_and_their_textures", current.Label);
        Assert.Equal(current.DesiredSize.Width, current.Bounds.Width, 1);
        Assert.True(Right(current) <= Left(bookmark), $"{Right(current)} runs past {Left(bookmark)}");
        Assert.True(navigation.OverflowSegment!.Bounds.Width > 0);
        Assert.All(crumbs.Take(hidden), segment => Assert.Equal(0, segment.Bounds.Width));

        // Wider, the whole path fits again: nothing folded, no mark; narrower again, it folds as before.
        ui.Window.Width = 2400;
        Pump();
        Assert.Equal(0, navigation.Segments.HiddenCount);
        Assert.Equal(0, navigation.OverflowSegment!.Bounds.Width);
        Assert.All(crumbs, segment => Assert.True(segment.Bounds.Width > 0));
        ui.Window.Width = 900;
        Pump();
        Assert.Equal(hidden, navigation.Segments.HiddenCount);

        // The "…" mark lists the folded folders, outermost first, and goes to the one picked.
        Point mark = navigation.OverflowSegment.TranslatePoint(new Point(navigation.OverflowSegment.Bounds.Width / 2, 12), ui.Window)!.Value;
        Click(ui.Window, mark);
        Hikari.RetroMenu menu = Assert.IsType<Hikari.RetroMenu>(navigation.OverflowMenu);
        Assert.Equal(path.Take(hidden), menu.Items.OfType<Hikari.RetroMenuItem>().Select(item => item.Text));
        menu.Items.OfType<Hikari.RetroMenuItem>().ElementAt(1).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Pump();
        Assert.Equal("x64/levels", ui.Bridge.CurrentPath.Replace('\\', '/'));
    }

    [AvaloniaFact]
    public void ACurrentFolderTooLongForTheBarIsCutShort()
    {
        Explorer ui = OpenExplorer(width: 760);
        string name = "a_folder_whose_name_is_far_too_long_to_fit_in_the_address_bar_at_this_width";
        Directory.CreateDirectory(Path.Combine(Work, "x64", name));
        ui.Bridge.Navigate($"x64/{name}");
        Pump();
        NavigationBar navigation = ui.Find<NavigationBar>();
        var bookmark = navigation.BookmarkButton;
        NavigationSegment current = navigation.Segments.GetVisualDescendants().OfType<NavigationSegment>().Last();
        Assert.Equal(name, current.Label);
        double right = current.TranslatePoint(new Point(current.Bounds.Width, 0), navigation)!.Value.X;
        Assert.True(right <= bookmark.TranslatePoint(default, navigation)!.Value.X);
        Assert.True(current.Bounds.Width > 40);
        // Shorter than the whole name would be, and trimmed with an ellipsis.
        var whole = new NavigationSegment();
        whole.Set(name, false, Hikari.Theme.Text);
        whole.Measure(Size.Infinity);
        Assert.True(current.Bounds.Width < whole.DesiredSize.Width - 100, $"{current.Bounds.Width} vs {whole.DesiredSize.Width}");
        Assert.Equal(TextTrimming.CharacterEllipsis, current.GetVisualDescendants().OfType<TextBlock>().Single().TextTrimming);
    }

    [AvaloniaFact]
    public void TheHomeMarkInAnRpfOpenedFromOutsideTheGameGoesToTheRpfsRoot()
    {
        Explorer ui = OpenExplorer();
        NavigationBar navigation = ui.Find<NavigationBar>();
        string elsewhere = Path.Combine(Path.GetTempPath(), $"hh-external-{Guid.NewGuid():N}");
        Directory.CreateDirectory(elsewhere);
        try
        {
            string external = SaveArchive(Path.Combine(elsewhere, "addon.rpf"), ("stream/readme.txt", "addon"));
            ui.Bridge.OpenArchive(external);
            Pump();
            ui.Bridge.ActivateEntry(ui.Bridge.EntriesModel.Select((item, row) => (item, row)).First(pair => pair.item.Name == "stream").row);
            Pump();
            Assert.Equal("stream", ui.Bridge.TabTitle);
            Assert.Equal("addon.rpf", Avalonia.Automation.AutomationProperties.GetName(navigation.RootSegment));

            // The home mark goes back to the RPF's root: the RPF stays open and the game is not shown.
            Point home = navigation.RootSegment.TranslatePoint(new Point(navigation.RootSegment.Bounds.Width / 2, 12), ui.Window)!.Value;
            Click(ui.Window, home);
            Assert.True(ui.Bridge.InArchive);
            Assert.True(ui.Bridge.ArchiveIsRoot);
            Assert.Equal(".", ui.Bridge.CurrentPath);
            Assert.Equal("addon.rpf", ui.Bridge.TabTitle);
            // At its root, the bar names the RPF.
            Assert.True(navigation.RootSegment.IsVisible);
            Assert.Equal("addon.rpf", navigation.RootSegment.Label);
            ui.Bridge.CloseArchive();
            Pump();
        }
        finally
        {
            Directory.Delete(elsewhere, recursive: true);
        }
    }

    [AvaloniaFact]
    public void ATextFileOpensInTheTextViewerOnItsOwnTab()
    {
        Explorer ui = OpenExplorer();
        const string meta = "<CHandlingDataMgr>\r\n  <Item>\r\n    <fInitialDriveForce value=\"0.3\" />\r\n"
            + "    <fInitialDriveMaxFlatVel value=\"160\" />\r\n  </Item>\r\n</CHandlingDataMgr>";
        Write(Path.Combine(Work, "handling.meta"), meta);
        File.WriteAllBytes(Path.Combine(Work, "binary.meta"), [0x52, 0x53, 0x43, 0x07, 0, 0, 0, 1]);
        ui.Bridge.Refresh();
        Pump();
        int RowOf(string name) => ui.Bridge.EntriesModel.Select((item, row) => (item, row)).First(pair => pair.item.Name == name).row;

        // A file that only has a text file's name is refused.
        ui.Bridge.ActivateEntry(RowOf("binary.meta"));
        Pump();
        Assert.Null(ui.Session.TextViewer);
        Assert.Equal("binary.meta isn't a text file", ui.Bridge.Status);

        ui.Bridge.ActivateEntry(RowOf("handling.meta"));
        Pump();
        TextViewer viewer = ui.Session.TextViewer!;
        Assert.True(viewer.IsOpen);
        Assert.False(ModalOverlay.IsOpen(ui.Window));
        Assert.Equal("handling.meta", ui.Bridge.TabTitle);
        Assert.Equal(["6 lines", "UTF-8", "CRLF", "XML"], new[] { viewer.LinesText.Text, viewer.EncodingText.Text, viewer.EndingText.Text, viewer.FormatText.Text });
        // It can be saved where it is, so the status has nothing to say yet.
        Assert.Equal("", viewer.StatusText.Text);
        // The app's own quiet scroll bars, both ways: the text can be wider than the view.
        Hikari.QuietScrollBar[] bars = [.. viewer.TextScroller.GetVisualDescendants().OfType<Hikari.QuietScrollBar>()];
        Assert.Equal([Avalonia.Layout.Orientation.Vertical, Avalonia.Layout.Orientation.Horizontal], bars.Select(bar => bar.Orientation));

        // Ctrl+F, then typing finds; F3 steps through the matches.
        Key(ui.Window, PhysicalKey.F, RawInputModifiers.Control);
        Assert.True(viewer.FindField.IsKeyboardFocusWithin);
        ui.Window.KeyTextInput("initialdrive");
        Pump();
        Assert.Equal(2, viewer.MatchCount);
        Assert.Equal("1 of 2", viewer.MatchText.Text);
        Assert.Equal(new TextPosition(2, 6), viewer.Lines.Selection.Start);
        Key(ui.Window, PhysicalKey.F3);
        Assert.Equal("2 of 2", viewer.MatchText.Text);
        Assert.Equal(3, viewer.Lines.Caret.Line);

        // Escape clears the find first; Ctrl+C copies the selection, or the whole file with none.
        Key(ui.Window, PhysicalKey.Escape);
        Assert.Equal("", viewer.FindField.Text);
        Assert.True(viewer.IsOpen);
        Key(ui.Window, PhysicalKey.C, RawInputModifiers.Control);
        Assert.Equal("InitialDrive", Clipboard.Text);
        viewer.Lines.MoveCaret(new TextPosition(0, 0));
        Key(ui.Window, PhysicalKey.C, RawInputModifiers.Control);
        Assert.Equal(meta, Clipboard.Text);
        Assert.Equal("Copied handling.meta", viewer.StatusText.Text);

        // Then Escape goes back to the folder, the file still open on its tab.
        Key(ui.Window, PhysicalKey.Escape);
        Pump();
        Assert.False(ui.Bridge.IsFileTab);
        Assert.True(viewer.IsOpen);
        // Closed, it is let go of, and the whole file with it.
        ui.Tabs.CloseTab(1);
        Pump();
        Assert.False(viewer.IsOpen);
        Assert.Empty(ui.Session.TextViewers);
    }

    [AvaloniaFact]
    public void ACsvFileOpensAsATableAndCanBeReadAsText()
    {
        Explorer ui = OpenExplorer();
        Write(Path.Combine(Work, "vehicles.csv"), "model,make,price\r\nadder,Truffade,1000000\r\nblista,Dinka,15000\r\n\"two\r\nlines\",x,1\r\n");
        ui.Bridge.Refresh();
        Pump();
        ui.Bridge.ActivateEntry(ui.Bridge.EntriesModel.Select((item, row) => (item, row)).First(pair => pair.item.Name == "vehicles.csv").row);
        Pump();
        TextViewer viewer = ui.Session.TextViewer!;
        Assert.True(viewer.ShowingTable);
        Assert.True(viewer.ViewSwitch.IsVisible);
        Assert.Equal(1, viewer.ViewSwitch.SelectedIndex);
        Assert.Equal("3 rows", viewer.LinesText.Text);
        Assert.Equal("Row 1 of 3", viewer.CaretText.Text);

        // Find marks the cells; the current match's row becomes current.
        viewer.FindField.Text = "dinka";
        Pump();
        Assert.Equal(1, viewer.MatchCount);
        Assert.Equal(2, viewer.Table.CurrentRow);
        Assert.Equal("blista,Dinka,15000", viewer.Copy());

        // The titles are searched too: a match in them leaves the current row where it is.
        viewer.FindField.Text = "make";
        Pump();
        Assert.Equal(1, viewer.MatchCount);
        Assert.Equal(2, viewer.Table.CurrentRow);
        Assert.Equal("1 of 1", viewer.MatchText.Text);
        // A value with a line break shows on one line, and is found as it shows.
        viewer.FindField.Text = "two lines";
        Pump();
        Assert.Equal(1, viewer.MatchCount);
        Assert.Equal(3, viewer.Table.CurrentRow);
        viewer.FindField.Text = "dinka";
        Pump();

        // As text, the same file by its lines.
        viewer.ShowTable(false);
        Assert.False(viewer.ShowingTable);
        Assert.Equal(0, viewer.ViewSwitch.SelectedIndex);
        Assert.Equal("6 lines", viewer.LinesText.Text);
        Assert.Equal(1, viewer.MatchCount);
    }

    [AvaloniaFact]
    public void WindowShortcutsActAndYieldToTheSearchField()
    {
        Explorer ui = OpenExplorer();
        ui.Bridge.Navigate("folder00");
        Pump();
        NavigationBar navigation = ui.Find<NavigationBar>();
        TextBox search = navigation.FindControl<TextBox>("QueryField")!;

        // F3 searches the folder, in the search row.
        Key(ui.Window, PhysicalKey.F3);
        Assert.True(ui.Bridge.IsSearching);
        Assert.True(search.IsFocused);
        ui.Window.KeyTextInput("ab");
        Pump();
        Assert.Equal("ab", ui.Bridge.SearchText);
        // Backspace edits the field instead of going up.
        Key(ui.Window, PhysicalKey.Backspace);
        Assert.Equal("a", ui.Bridge.SearchText);
        Assert.Equal("folder00", ui.Bridge.CurrentPath);
        Assert.Equal("", search.GetValue(Hikari.FlatTextField.KeyCapProperty));

        // Escape ends the search and gives the focus up; then Backspace goes up.
        Key(ui.Window, PhysicalKey.Escape);
        Assert.False(ui.Bridge.IsSearching);
        Assert.False(search.IsFocused);
        Key(ui.Window, PhysicalKey.Backspace);
        Assert.Equal(".", ui.Bridge.CurrentPath);

        Key(ui.Window, PhysicalKey.T, RawInputModifiers.Control);
        Assert.Equal(2, ui.Tabs.Tabs.Count);
        Assert.Equal(1, ui.Tabs.ActiveIndex);
        Key(ui.Window, PhysicalKey.W, RawInputModifiers.Control);
        Assert.Single(ui.Tabs.Tabs);
    }

    [AvaloniaFact]
    public void SearchMarksTheMatchedCharacters()
    {
        Explorer ui = OpenExplorer();
        ui.Bridge.SetSearch("LE00");
        Pump();
        EntryRow row = ui.Find<EntryTable>().GetVisualDescendants().OfType<EntryRow>().First();
        TextBlock name = row.GetVisualChildren().OfType<TextBlock>().First();
        var runs = name.Inlines!.OfType<Run>().ToList();
        Assert.Equal(["fi", "le00", "0.txt"], runs.Select(run => run.Text));
        Assert.Equal(FontWeight.Bold, runs[1].FontWeight);
        Assert.Equal(Hikari.Theme.Brass, runs[1].Foreground);
        Assert.Equal(TextDecorations.Underline, runs[1].TextDecorations);
    }

    [AvaloniaFact]
    public void TreeClickFocusesARowAndArrowsMoveTheFocus()
    {
        Explorer ui = OpenExplorer();
        // Tree rows: folder00, folder01; the root itself is not one.
        Click(ui.Window, new Point(120, TreeTop + 13));
        Assert.Equal(0, ui.Bridge.TreeFocusIndex);
        Key(ui.Window, PhysicalKey.ArrowDown);
        Assert.Equal(1, ui.Bridge.TreeFocusIndex);
        Key(ui.Window, PhysicalKey.Enter);
        Assert.Equal("folder01", ui.Bridge.CurrentPath);
    }

    [AvaloniaFact]
    public void GridArrowKeysMoveByCellsAndRows()
    {
        Explorer ui = OpenExplorer(files: 30);
        ui.Bridge.SetViewMode("grid");
        Pump();
        EntryGrid grid = ui.Find<EntryGrid>();
        int columns = grid.ColumnsVisible;
        Assert.Equal(Math.Max(1, (int)Math.Floor((grid.Bounds.Width - 12 - 20) / 148)), columns);
        // First cell: 10px content inset, the top margin scrolled away (contentY 0).
        Click(ui.Window, new Point(TableLeft + 10 + 74, GridTop + 56));
        Assert.Equal(0, ui.Bridge.SelectedIndex);
        Key(ui.Window, PhysicalKey.ArrowRight);
        Assert.Equal(1, ui.Bridge.SelectedIndex);
        Key(ui.Window, PhysicalKey.ArrowDown);
        Assert.Equal(1 + columns, ui.Bridge.SelectedIndex);
        Key(ui.Window, PhysicalKey.ArrowLeft, RawInputModifiers.Shift);
        Assert.Equal(2, ui.Bridge.SelectionCount);
    }

    [AvaloniaFact]
    public void GridMarqueeSelectsTheCellsItCrosses()
    {
        Explorer ui = OpenExplorer(files: 30);
        ui.Bridge.SetViewMode("grid");
        Pump();
        EntryGrid grid = ui.Find<EntryGrid>();
        double right = TableLeft + 10 + grid.ColumnsVisible * 148 + 4;
        ui.Window.MouseMove(new Point(right, GridTop + 40));
        ui.Window.MouseDown(new Point(right, GridTop + 40), MouseButton.Left);
        ui.Window.MouseMove(new Point(TableLeft + 10 + 148 + 160, GridTop + 120), RawInputModifiers.LeftMouseButton);
        Pump();
        Assert.True(grid.MarqueeActive);
        var expected = GridMath.IndicesInRect(ui.Bridge.EntriesModel.Count, grid.ColumnsVisible, 148, 112, 10, 10,
            TableLeft + 10 + 148 + 160 - TableLeft - 10, right - TableLeft - 10, 40, 120);
        Assert.Equal(expected.Count, ui.Bridge.SelectionCount);
        ui.Window.MouseUp(new Point(TableLeft + 300, GridTop + 120), MouseButton.Left);
    }

    [AvaloniaFact]
    public void AGridDragFromACellsCornerDrawsABoxASelectedCellDragsAndAltDrawsABoxFromTheIcon()
    {
        Explorer ui = OpenExplorer(files: 30);
        ui.Bridge.SetViewMode("grid");
        Pump();
        EntryGrid grid = ui.Find<EntryGrid>();
        int columns = grid.ColumnsVisible;
        Point At(int index, double x, double y) => grid.CellAt(index)!.TranslatePoint(new Point(x, y), ui.Window)!.Value;

        // A cell's corner is off its icon and name: a click selects the cell, a drag draws a box from it.
        Click(ui.Window, At(1, 6, 6));
        Assert.Equal(1, ui.Bridge.SelectedIndex);
        Assert.Equal(1, ui.Bridge.SelectionCount);
        Point corner = At(0, 6, 6);
        Point across = At(columns + 1, 74, 56);
        ui.Window.MouseMove(corner);
        ui.Window.MouseDown(corner, MouseButton.Left);
        ui.Window.MouseMove(across, RawInputModifiers.LeftMouseButton);
        Pump();
        Assert.True(grid.MarqueeActive);
        Assert.Equal(4, ui.Bridge.SelectionCount);
        ui.Window.MouseUp(across, MouseButton.Left);
        Pump();

        // A selected cell's corner takes the selection instead.
        Point selected = At(1, 140, 104);
        ui.Window.MouseMove(selected);
        ui.Window.MouseDown(selected, MouseButton.Left);
        ui.Window.MouseMove(across, RawInputModifiers.LeftMouseButton);
        Pump();
        Assert.False(grid.MarqueeActive);
        Assert.Equal("Dragging 4 items as copies", ui.Bridge.Status);
        ui.Window.MouseUp(across, MouseButton.Left);
        Pump();

        // From the icon, Alt held, a drag draws a box too.
        Point icon = At(2, 74, 33);
        Point below = At(columns + 2, 80, 60);
        ui.Window.MouseMove(icon, RawInputModifiers.Alt);
        ui.Window.MouseDown(icon, MouseButton.Left, RawInputModifiers.Alt);
        ui.Window.MouseMove(below, RawInputModifiers.LeftMouseButton | RawInputModifiers.Alt);
        Pump();
        Assert.True(grid.MarqueeActive);
        Assert.Equal(2, ui.Bridge.SelectionCount);
        ui.Window.MouseUp(below, MouseButton.Left, RawInputModifiers.Alt);
        Pump();
    }

    [AvaloniaFact]
    public void GridMathMatchesTheScript()
    {
        Assert.Equal(-1, GridMath.NavigationTarget(0, 0, 4, "down"));
        Assert.Equal(0, GridMath.NavigationTarget(-1, 10, 4, "left"));
        Assert.Equal(9, GridMath.NavigationTarget(8, 10, 4, "down"));
        Assert.Equal(4, GridMath.NavigationTarget(0, 10, 4, "down"));
        Assert.Equal([0, 1, 4, 5], GridMath.IndicesInRect(10, 4, 100, 100, 10, 10, 10, 200, 10, 200));
        Assert.Empty(GridMath.IndicesInRect(10, 4, 100, 100, 10, 10, 500, 600, 10, 200));
        Assert.Equal([8, 9], GridMath.IndicesInRect(10, 4, 100, 100, 10, 10, 10, 400, 250, 300));
    }

    [AvaloniaFact]
    public void EntryTextMarksTheFirstCaseInsensitiveMatch()
    {
        Assert.Equal((2, 3), EntryText.Match("x64a.rpf", "4A."));
        Assert.Equal((-1, 0), EntryText.Match("x64a.rpf", ""));
        Assert.Equal((-1, 0), EntryText.Match("x64a.rpf", "zz"));
    }

    [AvaloniaFact]
    public void LoadingViewAppearsOnly200MsIntoALoad()
    {
        Explorer ui = OpenExplorer(openGame: false);
        using var release = new ManualResetEventSlim();
        LoadHook = path =>
        {
            release.Wait(TimeSpan.FromSeconds(10));
            return FakeLoadedGame(path);
        };
        ExplorerViewModel.GameLoader = path => LoadHook!(path);
        GameLoadingView loading = ui.Find<GameLoadingView>();
        ui.Bridge.OpenGameAsync(Work);
        Pump(60);
        Assert.False(loading.IsVisible);
        Pump(300);
        Assert.True(ui.Bridge.GameLoading, "loading");
        Assert.True(loading.Revealed, "revealed");
        Assert.True(loading.IsVisible);
        release.Set();
        Settle(ui.Bridge);
        Pump();
        Assert.False(loading.IsVisible);
    }

    [AvaloniaFact]
    public void CtrlShiftEShowsTheSelectedItemInExplorer()
    {
        Explorer ui = OpenExplorer();
        var revealed = new List<(string Path, bool Select)>();
        Action<string, bool> reveal = ExplorerViewModel.RevealInExplorer;
        ExplorerViewModel.RevealInExplorer = (path, select) => revealed.Add((path, select));
        try
        {
            ui.Bridge.SelectEntry(RowFor(ui.Bridge, "file000.txt"));
            Key(ui.Window, PhysicalKey.E, RawInputModifiers.Control | RawInputModifiers.Shift);
            ui.Bridge.ClearEntrySelection();
            Key(ui.Window, PhysicalKey.E, RawInputModifiers.Control | RawInputModifiers.Shift);
            Assert.Equal([(Path.Combine(Work, "file000.txt"), true), (Work, false)], revealed);
        }
        finally
        {
            ExplorerViewModel.RevealInExplorer = reveal;
        }
    }

    [AvaloniaFact]
    public void TheCachePageRebuildsAndDeletesEachIndexAndOpensTheirFolder()
    {
        Explorer ui = OpenExplorer();
        var settings = new SettingsDialog(ui.Tabs);
        settings.Present(ui.Find<MenuRow>());
        Pump();
        settings.CacheGroup.Choose();
        Pump();
        Assert.True(settings.CachePage.IsVisible);
        Assert.Equal(SettingsDialog.CacheRoot, settings.CacheFolderText.Text);
        TimeSpan shown = SettingsDialog.CacheResultShown;
        SettingsDialog.CacheResultShown = TimeSpan.FromMilliseconds(50);
        Func<TopLevel?, DirectoryInfo, Task> open = SettingsDialog.OpenFolder;
        var opened = new List<string>();
        SettingsDialog.OpenFolder = (_, folder) => { opened.Add(folder.FullName); return Task.CompletedTask; };
        try
        {
            // Delete: both of the row's buttons are off while it runs, the one pressed says so, then Done, then back.
            Directory.CreateDirectory(HikariHopper.Core.AppCache.Folder);
            string tables = Path.Combine(HikariHopper.Core.AppCache.Folder, "0123456789ABCDEF.bin");
            File.WriteAllText(tables, "t");
            // Under each cache's name, its size: what its Delete frees.
            settings.RefreshCacheSizes();
            Assert.True(GameTextures.CacheSize >= 1);
            Assert.Equal(Core.Formatting.FormatSize(GameTextures.CacheSize), settings.TexturesRow.Detail);
            settings.DeleteTextures.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Assert.False(settings.DeleteTextures.IsEnabled);
            Assert.False(settings.RebuildTextures.IsEnabled);
            TestWait.Until(() => settings.DeleteTextures.Text == "Done", "the delete to be done");
            Assert.False(File.Exists(tables));
            Assert.Equal("Empty", settings.TexturesRow.Detail);
            TestWait.Until(() => settings.CacheWork.IsCompleted, "the button to come back");
            Assert.Equal("Delete", settings.DeleteTextures.Text);
            Assert.True(settings.DeleteTextures.IsEnabled && settings.RebuildTextures.IsEnabled);

            // Rebuild: the game searched in this session is read again from scratch.
            Core.Search.SearchIndex index = Core.Search.SearchIndex.ForGame(Work, null);
            Task made = index.Refresh();
            TestWait.Until(() => made.IsCompleted, "the index to be made");
            int read = index.ArchivesRead;
            settings.RebuildSearch.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Assert.Equal("Rebuilding…", settings.RebuildSearch.Text);
            Assert.False(settings.DeleteSearch.IsEnabled);
            TestWait.Until(() => settings.CacheWork.IsCompleted, "the rebuild to be done");
            Assert.True(index.ArchivesRead >= read);
            Assert.Equal("Rebuild", settings.RebuildSearch.Text);
            long searchBytes = Core.Search.SearchIndex.CacheSize;
            Assert.Equal(searchBytes == 0 ? "Empty" : Core.Formatting.FormatSize(searchBytes), settings.SearchRow.Detail);

            // Open folder shows the folder both caches live in.
            settings.OpenCacheFolder.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Pump();
            Assert.Equal([SettingsDialog.CacheRoot], opened);
        }
        finally
        {
            SettingsDialog.CacheResultShown = shown;
            SettingsDialog.OpenFolder = open;
        }
    }

    [AvaloniaFact]
    public void ACachesSizeCountsAWriteLeftUnfinishedWhichItsDeleteFrees()
    {
        // Each cache with nothing in it but a write a crash left unfinished.
        foreach ((string folder, Func<long> size, Func<bool> delete) in new (string, Func<long>, Func<bool>)[]
        {
            (HikariHopper.Core.AppCache.Folder, () => GameTextures.CacheSize, GameTextures.DeleteCache),
            (Core.Search.SearchIndex.CacheFolder, () => Core.Search.SearchIndex.CacheSize, Core.Search.SearchIndex.DeleteCache),
        })
        {
            Directory.CreateDirectory(folder);
            long before = size();
            string left = Path.Combine(folder, "0123456789ABCDEF.unfinished.tmp");
            File.WriteAllText(left, "unfinished");
            Assert.Equal(before + 10, size());
            Assert.True(delete());
            Assert.False(File.Exists(left));
            Assert.Equal(0, size());
        }
    }

    [AvaloniaFact]
    public void TheRailPatternDriftsOnInTheLoadingViewWhileAGameLoads()
    {
        Hikari.Motion.ReducedOverride = false;
        try
        {
            Explorer ui = OpenExplorer(openGame: false);
            RailPattern pattern = ui.Find<StartPage>().Pattern;
            GameLoadingView loading = ui.Find<GameLoadingView>();
            Assert.True(pattern.Animating);
            Assert.False(loading.Pattern.Animating);
            using var release = new ManualResetEventSlim();
            ExplorerViewModel.GameLoader = path =>
            {
                release.Wait(TimeSpan.FromSeconds(10));
                return FakeLoadedGame(path);
            };
            TestWait.Pump(100);
            ui.Bridge.OpenGameAsync(Work);
            TestWait.Until(() => ui.Bridge.GameLoading, "the game to start loading");
            Assert.False(pattern.Animating);
            double stopped = pattern.Offset;
            Assert.True(stopped > 0);
            // The loading view, once it shows, has the start page's background: the pattern, drifting on from where
            // the start page's stopped, with no dim over it; the start page's stands still behind it.
            TestWait.Until(() => loading.Revealed, "the loading view to show");
            Assert.True(loading.IsVisible);
            Assert.Equal(Hikari.Theme.WindowBg, loading.Background);
            Assert.True(loading.Pattern.Animating);
            Assert.False(pattern.Animating);
            // How far on from there, as the drift wraps after a repeat.
            double Moved() => (loading.Pattern.Offset - stopped + RailPattern.Repeat) % RailPattern.Repeat;
            Assert.InRange(Moved(), 0, RailPattern.Speed);
            TestWait.Pump(300);
            Assert.True(Moved() > 0);
            Assert.Equal(Avalonia.Media.Brushes.Transparent, loading.Overlay.Background);
            release.Set();
            Settle(ui.Bridge);
            Pump();
            // The game is open: the start page, and its pattern, are gone, and the loading view with its own.
            Assert.Empty(ui.Window.GetVisualDescendants().OfType<StartPage>());
            Assert.False(loading.IsVisible);
            Assert.False(pattern.Animating);
            Assert.False(loading.Pattern.Animating);
        }
        finally
        {
            Hikari.Motion.ReducedOverride = null;
        }
    }

    // Opens a game in a new explorer (one with a game open already in its first tab, when asked), the load held until the
    // loading view shows, with motion as given and the view's fade as long as given (its own, 320 ms, unless a test
    // needs to see it partway); a failure given fails the load.
    private (Explorer Ui, GameLoadingView Loading) LoadWithFade(bool motion, Exception? failure = null, int fade = 320, bool besideAGame = false)
    {
        GameLoadingView.FadeDuration = TimeSpan.FromMilliseconds(fade);
        Hikari.Motion.ReducedOverride = !motion;
        // Whatever loader a load before left behind, the first tab's game opens at once.
        ExplorerViewModel.GameLoader = FakeLoadedGame;
        Explorer ui = OpenExplorer(openGame: besideAGame);
        if (besideAGame)
        {
            ui.Tabs.NewTab();
            Pump();
        }
        GameLoadingView loading = ui.Find<GameLoadingView>();
        using var release = new ManualResetEventSlim();
        ExplorerViewModel.GameLoader = path =>
        {
            release.Wait(TimeSpan.FromSeconds(10));
            return failure is null ? FakeLoadedGame(path) : throw failure;
        };
        ExplorerViewModel tab = ui.Tabs.ActiveBridge!;
        tab.OpenGameAsync(Work);
        TestWait.Until(() => loading.Revealed && loading.IsVisible, "the loading view to show");
        release.Set();
        Settle(tab);
        return (ui, loading);
    }

    [AvaloniaFact]
    public void TheLoadingViewFadesOutOverTheOpenedGame()
    {
        try
        {
            (Explorer ui, GameLoadingView loading) = LoadWithFade(motion: true, fade: 1500);
            // The game is open under it: the view stays over it, its train still running, and fades out, letting
            // clicks through from the start.
            Assert.True(ui.Bridge.HasWorkspace);
            Assert.True(loading.Fading);
            Assert.True(loading.IsVisible);
            Assert.False(loading.IsHitTestVisible);
            Assert.True(loading.Overlay.IsRunning);
            TestWait.Until(() => loading.Opacity is > 0.05 and < 0.95, "the view to be fading");
            // Then it's gone, opaque again for the next load.
            TestWait.Until(() => !loading.IsVisible, "the fade to end");
            Assert.False(loading.Fading);
            Assert.Equal(1, loading.Opacity);
            Assert.True(loading.IsHitTestVisible);
            Assert.False(loading.Overlay.IsRunning);
            Assert.False(loading.Pattern.Animating);
        }
        finally
        {
            Hikari.Motion.ReducedOverride = null;
        }
    }

    [AvaloniaFact]
    public void NothingMovesUnderTheLoadingViewAsItFadesOutOverTheGameAndItsStrip()
    {
        try
        {
            GameLoadingView.FadeDuration = TimeSpan.FromMilliseconds(320);
            Hikari.Motion.ReducedOverride = false;
            Explorer ui = OpenExplorer(openGame: false);
            GameLoadingView loading = ui.Find<GameLoadingView>();
            TabStrip strip = ui.Find<TabStrip>();
            Rect Where(Visual visual) => new(visual.TranslatePoint(default, ui.Window)!.Value, visual.Bounds.Size);
            using var release = new ManualResetEventSlim();
            ExplorerViewModel.GameLoader = path =>
            {
                release.Wait(TimeSpan.FromSeconds(10));
                return FakeLoadedGame(path);
            };
            ui.Bridge.OpenGameAsync(Work);
            TestWait.Until(() => loading.Revealed && loading.IsVisible, "the loading view to show");
            // From the lone launcher, without a strip: the view covers the whole screen, as the start page did.
            Assert.False(strip.IsVisible);
            Rect view = Where(loading), train = Where(loading.Overlay);
            release.Set();
            Settle(ui.Bridge);
            // The game open, its strip and workspace come in under the fading view, which stays where it was, over them.
            Assert.True(loading.Fading);
            Assert.True(strip.IsVisible);
            Assert.True(view.Contains(Where(strip)));
            for (int frame = 0; frame < 12 && loading.IsVisible; frame++)
            {
                Assert.Equal(view, Where(loading));
                Assert.Equal(train, Where(loading.Overlay));
                TestWait.Pump(30);
            }
            TestWait.Until(() => !loading.IsVisible, "the fade to end");

            // Loaded again in that same tab, its strip showing now: the view sits under the strip.
            using var later = new ManualResetEventSlim();
            ExplorerViewModel.GameLoader = path =>
            {
                later.Wait(TimeSpan.FromSeconds(10));
                return FakeLoadedGame(path);
            };
            ui.Bridge.OpenGameAsync(Work);
            TestWait.Until(() => loading.Revealed && loading.IsVisible, "the later loading view to show");
            Assert.True(Where(loading).Top >= Where(strip).Bottom - 0.5);
            later.Set();
            Settle(ui.Bridge);
            TestWait.Until(() => !loading.IsVisible, "the later fade to end");

            // Loaded again from a new tab's start page, with the strip showing: the view sits under the strip, which
            // the other tab keeps using.
            ui.Tabs.NewTab();
            Pump();
            using var again = new ManualResetEventSlim();
            ExplorerViewModel.GameLoader = path =>
            {
                again.Wait(TimeSpan.FromSeconds(10));
                return FakeLoadedGame(path);
            };
            ui.Tabs.ActiveBridge!.OpenGameAsync(Work);
            TestWait.Until(() => loading.Revealed && loading.IsVisible, "the second loading view to show");
            Assert.True(strip.IsVisible);
            Assert.True(Where(loading).Top >= Where(strip).Bottom - 0.5);
            // The other tab closed while it loads: the strip stays until the view goes, so the view keeps its place.
            view = Where(loading);
            ui.Tabs.CloseTab(0);
            Pump();
            Assert.True(loading.IsVisible);
            Assert.Equal(view, Where(loading));
            again.Set();
            Settle(ui.Tabs);
        }
        finally
        {
            Hikari.Motion.ReducedOverride = null;
        }
    }

    [AvaloniaFact]
    public void ALoadBegunAsTheLoadingViewFadesBringsItBackAndAnotherTabTakesItAway()
    {
        try
        {
            // A load begun while it fades: back at once, opaque, taking clicks, and not fading.
            (Explorer ui, GameLoadingView loading) = LoadWithFade(motion: true, fade: 1500);
            Assert.True(loading.Fading);
            using var again = new ManualResetEventSlim();
            ExplorerViewModel.GameLoader = path =>
            {
                again.Wait(TimeSpan.FromSeconds(10));
                return FakeLoadedGame(path);
            };
            ui.Bridge.OpenGameAsync(Work);
            TestWait.Until(() => ui.Bridge.GameLoading, "the second load to start");
            Pump();
            Assert.False(loading.Fading);
            Assert.True(loading.IsVisible);
            Assert.True(loading.IsHitTestVisible);
            Assert.Equal(1, loading.Opacity);
            again.Set();
            Settle(ui.Bridge);
        }
        finally
        {
            Hikari.Motion.ReducedOverride = null;
        }
        try
        {
            // Another tab, with a game of its own, picked while it fades: gone, rather than fading again over that one.
            (Explorer ui, GameLoadingView loading) = LoadWithFade(motion: true, fade: 1500, besideAGame: true);
            Assert.True(loading.Fading);
            ui.Tabs.ActivateTab(0);
            Pump();
            Assert.True(ui.Tabs.ActiveBridge!.HasWorkspace);
            Assert.False(loading.Fading);
            Assert.False(loading.IsVisible);
        }
        finally
        {
            Hikari.Motion.ReducedOverride = null;
        }
    }

    // Opens a game in a new explorer's start page at once, too quickly for the loading view to show, with motion as
    // given and the fade as long as given.
    private (Explorer Ui, ExplorerScreen Screen) LoadQuickly(bool motion, int fade = 1500, bool besideAGame = false)
    {
        GameLoadingView.FadeDuration = TimeSpan.FromMilliseconds(fade);
        Hikari.Motion.ReducedOverride = !motion;
        ExplorerViewModel.GameLoader = FakeLoadedGame;
        Explorer ui = OpenExplorer(openGame: besideAGame);
        if (besideAGame)
        {
            ui.Tabs.NewTab();
            Pump();
        }
        ExplorerScreen screen = ui.Find<ExplorerScreen>();
        Assert.IsType<StartPage>(screen.Page);
        ExplorerViewModel tab = ui.Tabs.ActiveBridge!;
        tab.OpenGameAsync(Work);
        Settle(tab);
        Assert.True(tab.HasWorkspace);
        Assert.False(ui.Find<GameLoadingView>().Revealed);
        return (ui, screen);
    }

    [AvaloniaFact]
    public void AGameOpenedTooQuicklyForTheLoadingViewFadesTheStartPageOutOverIt()
    {
        try
        {
            // The workspace is in place at once, the start page over it, letting clicks through, fading out.
            (Explorer ui, ExplorerScreen screen) = LoadQuickly(motion: true);
            Assert.IsType<WorkspaceView>(screen.Page);
            StartPage leaving = Assert.IsType<StartPage>(screen.Leaving);
            Assert.True(leaving.IsEffectivelyVisible);
            Assert.False(leaving.IsHitTestVisible && ((Control)leaving.Parent!).IsHitTestVisible);
            TestWait.Until(() => ((Control)leaving.Parent!).Opacity is > 0.05 and < 0.95, "the start page to be fading");
            // Then it's gone, and lets go of the tab.
            TestWait.Until(() => screen.Leaving is null, "the fade to end");
            Assert.Null(leaving.DataContext);
            Assert.IsType<WorkspaceView>(screen.Page);
        }
        finally
        {
            Hikari.Motion.ReducedOverride = null;
        }
    }

    [AvaloniaFact]
    public void TheStartPageGoesAtOnceWithMotionReducedOrAnotherTab()
    {
        try
        {
            // Motion reduced: no fade.
            (Explorer ui, ExplorerScreen screen) = LoadQuickly(motion: false);
            Assert.IsType<WorkspaceView>(screen.Page);
            Assert.Null(screen.Leaving);
        }
        finally
        {
            Hikari.Motion.ReducedOverride = null;
        }
        try
        {
            // Another tab picked while it fades: gone at once.
            (Explorer ui, ExplorerScreen screen) = LoadQuickly(motion: true, besideAGame: true);
            Assert.NotNull(screen.Leaving);
            ui.Tabs.ActivateTab(0);
            Pump();
            Assert.Null(screen.Leaving);
        }
        finally
        {
            Hikari.Motion.ReducedOverride = null;
        }
        try
        {
            // A load slow enough for the loading view: it fades out, the start page doesn't.
            (Explorer ui, GameLoadingView loading) = LoadWithFade(motion: true, fade: 1500);
            Assert.True(loading.Fading);
            Assert.Null(ui.Find<ExplorerScreen>().Leaving);
        }
        finally
        {
            Hikari.Motion.ReducedOverride = null;
        }
    }

    [AvaloniaFact]
    public void TheLoadingViewGoesAtOnceWithMotionReduced()
    {
        try
        {
            (Explorer ui, GameLoadingView loading) = LoadWithFade(motion: false);
            Assert.True(ui.Bridge.HasWorkspace);
            Assert.False(loading.Fading);
            Assert.False(loading.IsVisible);
        }
        finally
        {
            Hikari.Motion.ReducedOverride = null;
        }
    }

    [AvaloniaFact]
    public void TheLoadingViewGoesAtOnceWhenTheLoadFails()
    {
        try
        {
            // Nothing opened to fade to.
            (Explorer ui, GameLoadingView loading) = LoadWithFade(motion: true, new IOException("no game here"));
            Assert.False(ui.Bridge.HasWorkspace);
            Assert.False(loading.Fading);
            Assert.False(loading.IsVisible);
        }
        finally
        {
            Hikari.Motion.ReducedOverride = null;
        }
    }

    [AvaloniaFact]
    public void TabStripActivatesAndClosesTabs()
    {
        Explorer ui = OpenExplorer();
        ui.Tabs.NewTab();
        Pump();
        TabStripTab[] tabs = ui.Window.GetVisualDescendants().OfType<TabStripTab>().ToArray();
        Assert.Equal(2, tabs.Length);
        Assert.Equal(220, tabs[1].Bounds.Width);
        // Hovering the inactive tab raises it a shade lighter than the strip.
        Point hover = tabs[0].TranslatePoint(new Point(tabs[0].Bounds.Width / 2, 16), ui.Window)!.Value;
        ui.Window.MouseMove(hover);
        Pump();
        using (var hovered = ui.Window.CaptureRenderedFrame()!)
            Assert.Equal(Hikari.Theme.TabBg.Color, Pixel(hovered, (int)hover.X, (int)hover.Y - 8));
        Click(ui.Window, tabs[0].TranslatePoint(new Point(30, 12), ui.Window)!.Value);
        Assert.Equal(0, ui.Tabs.ActiveIndex);
        Click(ui.Window, tabs[1].TranslatePoint(new Point(tabs[1].Bounds.Width - 14, 12), ui.Window)!.Value);
        Assert.Single(ui.Tabs.Tabs);
    }

    [AvaloniaFact]
    public void MovingATabKeepsTheActiveTab()
    {
        var tabs = new ExplorerTabsViewModel();
        ExplorerViewModel first = tabs.Tabs[0];
        tabs.NewTab();
        tabs.NewTab();
        ExplorerViewModel active = tabs.ActiveBridge;
        tabs.MoveTab(0, 2);
        Assert.Same(first, tabs.Tabs[2]);
        Assert.Same(active, tabs.ActiveBridge);
        Assert.Equal(1, tabs.ActiveIndex);
        tabs.MoveTab(1, 0);
        Assert.Equal(0, tabs.ActiveIndex);
        Assert.Same(active, tabs.ActiveBridge);
        tabs.MoveTab(0, 5);
        Assert.Same(active, tabs.Tabs[0]);
    }

    [AvaloniaFact]
    public void DraggingATabSlidesTheOthersAsideAndDropsItInPlace()
    {
        Explorer ui = OpenExplorer();
        ui.Tabs.NewTab();
        ui.Tabs.NewTab();
        ui.Tabs.ActivateTab(1);
        Pump();
        TabStrip strip = ui.Find<TabStrip>();
        ExplorerViewModel[] before = [.. ui.Tabs.Tabs];
        TabStripTab Drawn(ExplorerViewModel tab) =>
            ui.Window.GetVisualDescendants().OfType<TabStripTab>().Single(candidate => candidate.Tab == tab);
        double Offset(ExplorerViewModel tab) => TabStrip.SlideOffset((Control)Drawn(tab).Parent!);
        Point start = Drawn(before[0]).TranslatePoint(new Point(60, 16), ui.Window)!.Value;
        using IDisposable slow = SlowSlides();

        // A press alone, or a few pixels of jitter, is still a click.
        ui.Window.MouseMove(start);
        ui.Window.MouseDown(start, MouseButton.Left);
        ui.Window.MouseMove(start + new Point(3, 0), RawInputModifiers.LeftMouseButton);
        Assert.False(strip.Dragging);

        // Past the threshold the tab activates and follows the pointer; the tabs it passes slide aside.
        ui.Window.MouseMove(start + new Point(100, 0), RawInputModifiers.LeftMouseButton);
        Assert.True(strip.Dragging);
        Assert.Same(before[0], ui.Tabs.ActiveBridge);
        Assert.Equal(100, Offset(before[0]), 3);
        ui.Window.MouseMove(start + new Point(350, 0), RawInputModifiers.LeftMouseButton);
        Assert.Equal(350, Offset(before[0]), 3);
        Pump(20);
        double sliding = Offset(before[1]);
        Assert.InRange(sliding, -219.9, -0.1);  // on its way, not jumped
        TestWait.Until(() => Offset(before[1]) == -220 && Offset(before[2]) == -220, "the tabs to slide aside");
        Assert.Equal(-220, Offset(before[1]), 3);
        Assert.Equal(-220, Offset(before[2]), 3);

        // It can't leave the strip.
        ui.Window.MouseMove(start + new Point(900, 0), RawInputModifiers.LeftMouseButton);
        Assert.Equal(440, Offset(before[0]), 3);

        // Dropped past the last tab's middle, it lands last and eases the rest of the way in.
        ui.Window.MouseMove(start + new Point(400, 0), RawInputModifiers.LeftMouseButton);
        ui.Window.MouseUp(start + new Point(400, 0), MouseButton.Left);
        Assert.False(strip.Dragging);
        Assert.Equal([before[1], before[2], before[0]], ui.Tabs.Tabs);
        Assert.Equal(2, ui.Tabs.ActiveIndex);
        Assert.Same(before[0], ui.Tabs.ActiveBridge);
        Assert.Equal(0, Offset(before[1]), 3);
        Assert.Equal(0, Offset(before[2]), 3);
        Assert.InRange(Offset(before[0]), -40.1, 0);
        TestWait.Until(() => Offset(before[0]) == 0, "the dropped tab to settle");
        Assert.Equal(new Point(14 + 440, 42), Drawn(before[0]).TranslatePoint(default, ui.Window)!.Value);
    }

    [AvaloniaFact]
    public void ClosingATabGlidesTheRestIntoPlace()
    {
        Explorer ui = OpenExplorer();
        ui.Tabs.NewTab();
        // The tab that is left at the end has a game, so the strip stays: a lone empty tab hides it.
        ui.Tabs.ActiveBridge.OpenGame(Work);
        ui.Tabs.NewTab();
        Pump();
        TabStrip strip = ui.Find<TabStrip>();
        ExplorerViewModel[] before = [.. ui.Tabs.Tabs];
        TabStripTab Drawn(ExplorerViewModel tab) =>
            ui.Window.GetVisualDescendants().OfType<TabStripTab>().Single(candidate => candidate.Tab == tab);
        double Offset(ExplorerViewModel tab) => TabStrip.SlideOffset((Control)Drawn(tab).Parent!);
        Control plus = strip.FindControl<Control>("NewTabButton")!;
        double plusLeft = plus.TranslatePoint(default, ui.Window)!.Value.X;
        using IDisposable slow = SlowSlides();

        // Closing the first tab: the others start where they were drawn and glide one tab left.
        TabStripTab first = Drawn(before[0]);
        Click(ui.Window, first.TranslatePoint(new Point(first.Bounds.Width - 14, 16), ui.Window)!.Value);
        Assert.Equal([before[1], before[2]], ui.Tabs.Tabs);
        Pump(20);
        Assert.InRange(Offset(before[1]), 0.1, 219.9);
        Assert.InRange(Offset(before[2]), 0.1, 219.9);
        Assert.InRange(TabStrip.SlideOffset(plus), 0.1, 219.9);
        TestWait.Until(() => Offset(before[1]) == 0 && Offset(before[2]) == 0 && TabStrip.SlideOffset(plus) == 0,
            "the tabs to glide into place");
        Assert.Equal(new Point(14, 42), Drawn(before[1]).TranslatePoint(default, ui.Window)!.Value);
        Assert.Equal(plusLeft - 220, plus.TranslatePoint(default, ui.Window)!.Value.X, 3);

        // Closing the last one moves nothing but the button.
        TabStripTab last = Drawn(before[2]);
        Click(ui.Window, last.TranslatePoint(new Point(last.Bounds.Width - 14, 16), ui.Window)!.Value);
        Pump(20);
        Assert.Equal(0, Offset(before[1]), 3);
        Assert.InRange(TabStrip.SlideOffset(plus), 0.1, 219.9);
        TestWait.Until(() => Math.Abs(plus.TranslatePoint(default, ui.Window)!.Value.X - (plusLeft - 440)) < 0.0005, "the new-tab button to glide into place");
    }

    [AvaloniaFact]
    public void ClosingTheFirstOfSeveralTabsLetsTheLastGlideInWhole()
    {
        Explorer ui = OpenExplorer();
        for (int index = 0; index < 3; index++)
        {
            ui.Tabs.NewTab();
            ui.Tabs.ActiveBridge.OpenGame(Work);
        }
        Pump();
        TabStrip strip = ui.Find<TabStrip>();
        ExplorerViewModel[] before = [.. ui.Tabs.Tabs];
        TabStripTab Drawn(ExplorerViewModel tab) =>
            ui.Window.GetVisualDescendants().OfType<TabStripTab>().Single(candidate => candidate.Tab == tab);
        double Offset(ExplorerViewModel tab) => TabStrip.SlideOffset((Control)Drawn(tab).Parent!);
        Assert.True(strip.ListClips);
        using IDisposable slow = SlowSlides();

        // The list is already as narrow as three tabs; the last of them glides in from past its edge, drawn whole.
        TabStripTab first = Drawn(before[0]);
        Click(ui.Window, first.TranslatePoint(new Point(first.Bounds.Width - 14, 16), ui.Window)!.Value);
        Pump(20);
        Assert.InRange(Offset(before[3]), 0.1, 219.9);
        Assert.False(strip.ListClips);
        TestWait.Until(() => Offset(before[3]) == 0, "the tabs to glide into place");
        TestWait.Until(() => strip.ListClips, "the list to clip again once the tabs are in place");

        // Given tabs as they glide, until they overflow the list, it clips again at once, the glide not done.
        first = Drawn(before[1]);
        Click(ui.Window, first.TranslatePoint(new Point(first.Bounds.Width - 14, 16), ui.Window)!.Value);
        Pump(20);
        Assert.False(strip.ListClips);
        for (int index = 0; index < 4; index++)
            ui.Tabs.NewTab();
        Pump(20);
        Assert.True(strip.ListClips);
        Assert.NotEqual(0, Offset(before[3]));
    }

    [AvaloniaFact]
    public void TabsThatOverflowTheStripStayClippedAsOneCloses()
    {
        Explorer ui = OpenExplorer(width: 900);
        for (int index = 0; index < 6; index++)
        {
            ui.Tabs.NewTab();
            ui.Tabs.ActiveBridge.OpenGame(Work);
        }
        Pump();
        TabStrip strip = ui.Find<TabStrip>();
        using IDisposable slow = SlowSlides();
        ui.Tabs.CloseTab(0);
        Pump(20);
        // They scroll in the list, so what lies past its edge stays hidden while they glide.
        Assert.True(strip.ListClips);
    }

    [AvaloniaFact]
    public void GameTabsShowTheirEditionAndTellTheirPath()
    {
        Explorer ui = OpenExplorer();
        string enhanced = MakeGame("Enhanced", "GTA5_Enhanced.exe");
        ui.Tabs.NewTab();
        ui.Tabs.ActiveBridge.OpenGame(enhanced);
        ui.Tabs.NewTab();
        Pump();
        TabStripTab[] tabs = ui.Window.GetVisualDescendants().OfType<TabStripTab>().ToArray();
        Assert.Equal(3, tabs.Length);

        // A sand V for Legacy, a green one for Enhanced, in place of the folder glyph.
        Assert.True(tabs[0].EditionMark.IsVisible);
        Assert.False(tabs[0].Glyph.IsVisible);
        Assert.Equal(Gta5Game.Legacy, tabs[0].EditionMark.Shown.Id);
        Assert.True(tabs[1].EditionMark.IsVisible);
        Assert.Equal(Gta5Game.Enhanced, tabs[1].EditionMark.Shown.Id);
        // The tooltip is just the path.
        Assert.Equal(enhanced, tabs[1].TipText);
        Assert.Equal(Work.TrimEnd(Path.DirectorySeparatorChar), tabs[0].TipText);

        // A new tab keeps its folder and has nothing to tell.
        Assert.False(tabs[2].EditionMark.IsVisible);
        Assert.True(tabs[2].Glyph.IsVisible);
        Assert.Equal("", tabs[2].TipText);
        Assert.False(ToolTip.GetServiceEnabled(tabs[2].TipHost));
        Assert.True(ToolTip.GetServiceEnabled(tabs[1].TipHost));

        // Opening a game there swaps the glyph for its mark.
        ui.Tabs.ActiveBridge.OpenGame(enhanced);
        Pump();
        Assert.True(tabs[2].EditionMark.IsVisible);
        Assert.Equal(Gta5Game.Enhanced, tabs[2].EditionMark.Shown.Id);

        // The V itself is drawn in its colour: solid where its arms meet, open between them above.
        using var frame = ui.Window.CaptureRenderedFrame()!;
        Point Inside(double x, double y) => tabs[1].EditionMark.TranslatePoint(new Point(x, y), ui.Window)!.Value;
        Assert.Equal(Hikari.Theme.Selection.Color, Pixel(frame, (int)Inside(7.5, 10).X, (int)Inside(7.5, 10).Y));
        Assert.NotEqual(Hikari.Theme.Selection.Color, Pixel(frame, (int)Inside(7.5, 4).X, (int)Inside(7.5, 4).Y));
    }

    [AvaloniaFact]
    public void FoldersShowTheirItemCountInTheSizeColumnAndNoType()
    {
        Explorer ui = OpenExplorer(files: 2, folders: 3);
        Write(Path.Combine(Work, "folder00", "a.txt"), "a");
        Write(Path.Combine(Work, "folder00", "b.txt"), "b");
        Write(Path.Combine(Work, "folder01", "c.txt"), "c");
        ui.Bridge.Refresh();
        Pump();
        EntryTable table = ui.Find<EntryTable>();
        TextBlock[] Cells(string name) => table.GetVisualDescendants().OfType<EntryRow>()
            .Single(row => row.Item?.Name == name).GetVisualChildren().OfType<TextBlock>().Where(cell => cell.IsVisible).ToArray();

        // Name, type and size only: the count no longer trails the name, and only search results show a location.
        TextBlock[] full = Cells("folder00");
        Assert.Equal(3, full.Length);
        Assert.Equal(("", "2 items"), (full[1].Text, full[2].Text));
        Assert.Equal(Hikari.Theme.TextFaint, full[2].Foreground);
        Assert.Equal("1 item", Cells("folder01")[2].Text);
        Assert.Equal(("", "Empty"), (Cells("folder02")[1].Text, Cells("folder02")[2].Text));

        // Files are unchanged.
        EntryItem file = ui.Bridge.EntriesModel.First(item => item.Name == "file001.txt");
        TextBlock[] fileCells = Cells("file001.txt");
        Assert.Equal((file.Kind, file.SizeLabel), (fileCells[1].Text, fileCells[2].Text));
        Assert.Equal(Hikari.Theme.TextRow, fileCells[2].Foreground);

        // The grid cell says the same.
        ui.Bridge.SetViewMode("grid");
        Pump();
        EntryGridCell cell = ui.Window.GetVisualDescendants().OfType<EntryGridCell>().First(candidate => candidate.Item?.Name == "folder02");
        Assert.Equal("Empty", cell.SizeText.Text);
    }

    [AvaloniaFact]
    public void TheTitleRowStillMaximizesAndItsMenusOpenBelowIt()
    {
        Explorer ui = OpenExplorer();
        // The empty part of the title row is the window's caption to Windows, which moves the window from it and
        // maximizes or restores it on a double click; the menus in the row take their own clicks.
        var empty = new Point(700, 19);
        Visual? under = ui.Window.GetVisualAt(empty);
        Assert.NotNull(under);
        Assert.Contains(WindowDecorationsElementRole.TitleBar,
            under!.GetSelfAndVisualAncestors().Select(visual => Avalonia.Controls.Chrome.WindowDecorationProperties.GetElementRole(visual)));

        MenuRow menus = ui.Find<MenuRow>();
        Hikari.MenuBarButton file = menus.FileButton;
        Point center = file.TranslatePoint(new Point(file.Bounds.Width / 2, file.Bounds.Height / 2), ui.Window)!.Value;
        Click(ui.Window, center);
        Hikari.RetroMenu menu = menus.MenuFor(file);
        Assert.True(menu.IsOpen);
        Assert.True(file.MenuOpen);
        // The menu hangs from its title: its frame starts at the title's bottom-left corner and
        // leaves the title's width open on top.
        Assert.Equal(file.TranslatePoint(new Point(0, file.Bounds.Height), ui.Window), menu.TranslatePoint(default, ui.Window));
        Assert.Equal(file.Bounds.Width, menu.ConnectionWidth);
        // Its shadow falls below it, over the window, with nothing clipping it.
        Assert.False(menu.ClipToBounds);
        using (var frame = ui.Window.CaptureRenderedFrame()!)
        {
            Point below = menu.TranslatePoint(new Point(menu.Bounds.Width / 2, menu.Bounds.Height + 4), ui.Window)!.Value;
            Point clear = menu.TranslatePoint(new Point(menu.Bounds.Width / 2, menu.Bounds.Height + 40), ui.Window)!.Value;
            Color shaded = Pixel(frame, (int)below.X, (int)below.Y);
            Color plain = Pixel(frame, (int)clear.X, (int)clear.Y);
            Assert.True(shaded.R + shaded.G + shaded.B < plain.R + plain.G + plain.B, $"{shaded} is no darker than {plain}");
        }
        menu.Close();
    }

    [AvaloniaFact]
    public void PointingAtAnotherTitleWhileAMenuIsOpenOpensThatMenu()
    {
        Explorer ui = OpenExplorer();
        MenuRow menus = ui.Find<MenuRow>();
        Point CentreOf(Hikari.MenuBarButton title) =>
            title.TranslatePoint(new Point(title.Bounds.Width / 2, title.Bounds.Height / 2), ui.Window)!.Value;

        // With no menu open, pointing at a title only lights it.
        ui.Window.MouseMove(CentreOf(menus.EditButton));
        Pump(20);
        Assert.False(menus.MenuFor(menus.EditButton).IsOpen);

        Click(ui.Window, CentreOf(menus.FileButton));
        Assert.True(menus.MenuFor(menus.FileButton).IsOpen);
        // Pointing at another title swaps the open menu for that one, one at a time.
        foreach (Hikari.MenuBarButton title in new[] { menus.EditButton, menus.ViewButton, menus.GoButton, menus.ToolsButton, menus.HelpButton, menus.FileButton })
        {
            ui.Window.MouseMove(CentreOf(title));
            Pump(20);
            Assert.True(menus.MenuFor(title).IsOpen);
            Assert.True(title.MenuOpen);
            Assert.Single(new[] { menus.FileButton, menus.EditButton, menus.ViewButton, menus.GoButton, menus.ToolsButton, menus.HelpButton }, other => menus.MenuFor(other).IsOpen);
        }
        menus.MenuFor(menus.FileButton).Close();
        Pump(20);
        Assert.False(menus.FileButton.MenuOpen);
    }

    [AvaloniaFact]
    public void StatusBarShowsTheGameItsItemsAndWhatIsSelected()
    {
        Explorer ui = OpenExplorer();
        StatusBar status = ui.Find<StatusBar>();
        Assert.Equal("GTA V Legacy", ui.Bridge.GameEdition);
        // The game in a well of its own at the start, with its edition's mark, as on its tab.
        Assert.True(status.Edition.IsVisible);
        Assert.Equal("GTA V Legacy", status.EditionText.Text);
        Assert.Equal(Gta5Game.Legacy, status.EditionMark.Edition);
        Assert.Equal(Hikari.Theme.InsetBg, status.Edition.Background);
        // The load confirmation only repeats the game's well.
        Assert.Equal("Loaded GTA V Legacy", ui.Bridge.Status);
        Assert.Equal("", status.VisibleStatus);
        Assert.False(StatusBar.StatusWorthShowing("Loaded GTA V Legacy", "GTA V Legacy"));
        Assert.True(StatusBar.StatusWorthShowing("Dragging one item as a copy", "GTA V Legacy"));
        Assert.True(StatusBar.StatusWorthShowing("Opened sample.rpf", ""));
        Assert.False(StatusBar.StatusWorthShowing("", ""));

        string[] texts = status.GetVisualDescendants().OfType<TextBlock>().Select(text => text.Text ?? "").ToArray();
        Assert.DoesNotContain(texts, text => text.Contains("FiveFury") || text.Contains("Ctrl+O") || text.Contains("F3"));
        // No key hints, and no lamp.
        Assert.Empty(status.GetVisualDescendants().OfType<Hikari.KeyCap>());
        Assert.Empty(status.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Ellipse>());

        // What is selected, on the right: how many and how big.
        Assert.Equal("", status.SelectionText.Text);
        ui.Bridge.SelectEntry(0);
        ui.Bridge.SelectEntry(1, KeyModifiers.Control);
        Pump();
        Assert.Equal($"2 selected · {ui.Bridge.SelectedSize}", status.SelectionText.Text);
        Assert.Equal("1 selected", StatusBar.Selection(1, ""));
        ui.Bridge.ClearEntrySelection();
        Pump();
        Assert.Equal("", status.SelectionText.Text);

        // A standalone archive has no edition, so no well.
        ui.Bridge.CloseArchive();
        ui.Tabs.NewTab();
        Pump();
        Assert.Equal("", ui.Tabs.ActiveBridge.GameEdition);
    }

    private static Color Pixel(Avalonia.Media.Imaging.WriteableBitmap frame, int x, int y) => TestPixels.At(frame, x, y);

    private DataTransfer DroppedFile(TopLevel top, string name, bool fromExplorer = false)
    {
        string source = Path.Combine(Directory.CreateDirectory(Path.Combine(Work, "..", "outside")).FullName, name);
        File.WriteAllText(source, "dropped");
        var data = new DataTransfer();
        Avalonia.Platform.Storage.IStorageFile? file = top.StorageProvider.TryGetFileFromPathAsync(new Uri(source)).GetAwaiter().GetResult();
        Assert.NotNull(file);
        data.Add(DataTransferItem.CreateFile(file));
        if (fromExplorer)
            data.Add(DataTransferItem.Create(EntryPointerArea.EntryDragFormat, [(byte)'1']));
        return data;
    }

    [AvaloniaFact]
    public void ExternalFilesDroppedOnTheEntriesAreImported()
    {
        Explorer ui = OpenExplorer();
        ExternalFileDropArea dropArea = ui.Find<ExternalFileDropArea>();
        DataTransfer data = DroppedFile(ui.Window, "dropped.txt");
        var point = new Point(700, 400);
        ui.Window.DragDrop(point, Avalonia.Input.Raw.RawDragEventType.DragEnter, data, DragDropEffects.Copy);
        Pump();
        Assert.True(dropArea.HighlightVisible);
        ui.Window.DragDrop(new Point(500, 300), Avalonia.Input.Raw.RawDragEventType.DragOver, data, DragDropEffects.Copy);
        Pump();
        Assert.True(dropArea.HighlightVisible);
        ui.Window.DragDrop(point, Avalonia.Input.Raw.RawDragEventType.Drop, data, DragDropEffects.Copy);
        Settle(ui.Bridge);
        Pump();
        Assert.False(dropArea.HighlightVisible);
        Assert.True(File.Exists(Path.Combine(Work, "dropped.txt")), ui.Bridge.Status);
    }

    [AvaloniaFact]
    public void TheExplorersOwnDragsAreRefused()
    {
        Explorer ui = OpenExplorer();
        ExternalFileDropArea dropArea = ui.Find<ExternalFileDropArea>();
        DataTransfer data = DroppedFile(ui.Window, "own.txt", fromExplorer: true);
        ui.Window.DragDrop(new Point(700, 400), Avalonia.Input.Raw.RawDragEventType.DragEnter, data, DragDropEffects.Copy);
        Pump();
        Assert.False(dropArea.HighlightVisible);
        Assert.False(dropArea.Accepts(data));
        ui.Window.DragDrop(new Point(700, 400), Avalonia.Input.Raw.RawDragEventType.Drop, data, DragDropEffects.Copy);
        Settle(ui.Bridge);
        Assert.False(File.Exists(Path.Combine(Work, "own.txt")));
    }

    [AvaloniaFact]
    public void DraggingAnEntryStagesItAsACopy()
    {
        Explorer ui = OpenExplorer();
        // The press is on the name: the rest of the row draws a box.
        Point start = Row(3, TableLeft + 60);
        ui.Window.MouseMove(start);
        ui.Window.MouseDown(start, MouseButton.Left);
        ui.Window.MouseMove(new Point(start.X + 6, start.Y), RawInputModifiers.LeftMouseButton);
        Pump();
        Assert.DoesNotContain("Dragging", ui.Bridge.Status);
        ui.Window.MouseMove(new Point(start.X + 12, start.Y), RawInputModifiers.LeftMouseButton);
        Pump();
        Assert.Equal("Dragging one item as a copy", ui.Bridge.Status);
        ui.Window.MouseUp(new Point(start.X + 12, start.Y), MouseButton.Left);
    }

    [AvaloniaFact]
    public void WheelGlidesOneNotchAtATime()
    {
        Explorer ui = OpenExplorer(files: 80);
        ScrollViewer scroller = ui.Find<EntryTable>().FindControl<ScrollViewer>("Scroller")!;
        ui.Window.MouseMove(new Point(600, 400));
        ui.Window.MouseWheel(new Point(600, 400), new Vector(0, -1));
        Pump(30);
        Assert.InRange(scroller.Offset.Y, 1, SmoothScrolling.NotchDistance - 1);
        TestWait.Until(() => Math.Abs(scroller.Offset.Y - SmoothScrolling.NotchDistance) < 0.0005, "the glide to cover a notch");
    }

    [AvaloniaFact]
    public void FastWheelTurnsAddUp()
    {
        Explorer ui = OpenExplorer(files: 80);
        ScrollViewer scroller = ui.Find<EntryTable>().FindControl<ScrollViewer>("Scroller")!;
        ui.Window.MouseMove(new Point(600, 400));
        // Notches that arrive mid-glide extend it instead of restarting from where the view is.
        for (int notch = 0; notch < 3; notch++)
        {
            ui.Window.MouseWheel(new Point(600, 400), new Vector(0, -1));
            Pump(15);
        }
        TestWait.Until(() => Math.Abs(scroller.Offset.Y - 3 * SmoothScrolling.NotchDistance) < 0.0005, "the glides to add up");
    }

    [AvaloniaFact]
    public void WheelAtAnEndStretchesTheListAndSpringsBack()
    {
        Explorer ui = OpenExplorer(files: 80);
        ScrollViewer scroller = ui.Find<EntryTable>().FindControl<ScrollViewer>("Scroller")!;
        Control rows = (Control)scroller.Content!;
        ui.Window.MouseMove(new Point(600, 400));

        ui.Window.MouseWheel(new Point(600, 400), new Vector(0, 1));
        Pump(40);
        Assert.Equal(0, scroller.Offset.Y);
        Assert.True(rows.RenderTransform is Avalonia.Media.TranslateTransform { Y: > 0 }, "The top of the list should stretch down");
        // It springs back in sub-pixel steps; whole-pixel steps look choppy over a few pixels.
        var stretches = new List<double>();
        for (int sample = 0; sample < 20; sample++)
        {
            if (rows.RenderTransform is Avalonia.Media.TranslateTransform translate)
                stretches.Add(translate.Y);
            Pump(15);
        }
        Assert.Contains(stretches, y => Math.Abs(y - Math.Round(y)) > 0.01);
        TestWait.Until(() => rows.RenderTransform is null, "the list to spring back");

        // The bottom stretches the other way.
        scroller.Offset = scroller.Offset.WithY(scroller.Extent.Height - scroller.Viewport.Height);
        Pump();
        ui.Window.MouseWheel(new Point(600, 400), new Vector(0, -1));
        Pump(40);
        Assert.True(rows.RenderTransform is Avalonia.Media.TranslateTransform { Y: < 0 }, "The bottom of the list should stretch up");
        TestWait.Until(() => rows.RenderTransform is null, "the list to spring back");
    }

    [AvaloniaFact]
    public void DraggingTheScrollbarTakesOverFromAGlide()
    {
        Explorer ui = OpenExplorer(files: 80);
        ScrollViewer scroller = ui.Find<EntryTable>().FindControl<ScrollViewer>("Scroller")!;
        ui.Window.MouseMove(new Point(600, 400));
        // The clocks are held from the wheel to the press, so the glide is still under way however long the test's
        // own work between them takes.
        TestClock.Hold();
        ui.Window.MouseWheel(new Point(600, 400), new Vector(0, -3));
        Pump(20);
        // Pressing the scrollbar thumb (near the top of the lane at the panel's right edge) stops the
        // glide where it is.
        var lane = new Point(1346, 200);
        ui.Window.MouseMove(lane);
        ui.Window.MouseDown(lane, MouseButton.Left);
        Pump(20);
        TestClock.Release();
        double held = scroller.Offset.Y;
        Assert.InRange(held, 1, 3 * SmoothScrolling.NotchDistance - 1);
        Pump(150);
        Assert.Equal(held, scroller.Offset.Y, 3);
        ui.Window.MouseUp(lane, MouseButton.Left);
    }

    [AvaloniaFact]
    public void ListFollowsTheCurrentRowLikeQtListView()
    {
        Explorer ui = OpenExplorer(files: 80);
        ScrollViewer scroller = ui.Find<EntryTable>().FindControl<ScrollViewer>("Scroller")!;
        // From no current row the view jumps to show the new one.
        ui.Bridge.SelectEntry(60);
        Pump();
        Assert.Equal(61 * 26 - scroller.Viewport.Height, scroller.Offset.Y, 3);
        // Moving the current row far away glides there (400px/s), so the view has not moved yet.
        ui.Bridge.SelectEntry(5);
        Pump(50);
        Assert.Equal(61 * 26 - scroller.Viewport.Height, scroller.Offset.Y, 3);
    }
}
