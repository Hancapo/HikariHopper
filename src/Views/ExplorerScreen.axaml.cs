using System.ComponentModel;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Threading;
using HikariHopper.ViewModels;

namespace HikariHopper.Views;

/// <summary>
/// The explorer interface inside the main window (port of <c>ExplorerScreen.qml</c>). Its DataContext
/// is the <see cref="ExplorerTabsViewModel"/>; the page Loader shows a <see cref="WorkspaceView"/> while
/// the active tab has a workspace and a <see cref="StartPage"/> otherwise.
/// </summary>
public partial class ExplorerScreen : UserControl
{
    private ExplorerTabsViewModel? tabs;
    private ExplorerViewModel? bridge;
    private IDisposable? leavingEnd;

    public ExplorerScreen()
    {
        InitializeComponent();
        Menu.WorldShown = () => (PageHost.Content as WorkspaceView)?.World;
        Menu.SearchRequested += (_, _) => Bridge?.RequestSearchFocus();
        // Gone: placed again for the next load, and the strip it kept, if any, let go.
        LoadingView.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && !LoadingView.IsVisible)
                RefreshStrip();
        };
    }

    /// <summary>
    /// The File/Edit/View/Go/Help bar. The window shows it in its title row
    /// (<see cref="Hikari.WindowTitleBar.LeadingContent"/>); it acts on these tabs.
    /// </summary>
    public MenuRow Menu { get; } = new();

    /// <summary>The editor of a tab that shows a file, which is its page; set by the session, which has one per tab.</summary>
    public Func<ExplorerViewModel, Control?>? FileEditor { get; init; }

    /// <summary>The page currently shown (a <see cref="WorkspaceView"/>, a file's editor or a <see cref="StartPage"/>).</summary>
    public Control? Page => (FileHost.Content ?? PageHost.Content) as Control;

    private ExplorerTabsViewModel? Tabs => DataContext as ExplorerTabsViewModel;

    private ExplorerViewModel? Bridge => Tabs?.ActiveBridge;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (tabs is not null)
        {
            tabs.PropertyChanged -= OnTabsPropertyChanged;
            tabs.Tabs.CollectionChanged -= OnTabsChanged;
        }
        tabs = Tabs;
        if (tabs is not null)
        {
            tabs.PropertyChanged += OnTabsPropertyChanged;
            tabs.Tabs.CollectionChanged += OnTabsChanged;
        }
        Menu.DataContext = tabs;
        TrackBridge();
    }

    private void OnTabsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ExplorerTabsViewModel.ActiveBridge))
            TrackBridge();
    }

    private void OnTabsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        // The folder's page set aside goes with its tab.
        if (FileHost.Content is not null && PageHost.Content is WorkspaceView { DataContext: ExplorerViewModel aside } && tabs?.Tabs.Contains(aside) == false)
            Show(null);
        RefreshStrip();
    }

    /// <summary>
    /// The tab strip, hidden while the window's only tab is the launcher: there is nothing to switch
    /// to. It comes back with a second tab, and with the workspace a game or archive opens; not while
    /// it loads, which would push the launcher, and then the loading cover, down under it.
    /// </summary>
    public bool StripVisible => tabs is null || bridge is null || tabs.Tabs.Count > 1 || bridge.HasWorkspace;

    private void RefreshStrip()
    {
        // While the loading view shows under the strip, the strip stays, though the tabs beside this one close, so the
        // view keeps its place until it goes.
        Strip.IsVisible = StripVisible || (LoadingView.IsVisible && Grid.GetRow(LoadingView) == 1);
        PlaceLoadingView();
    }

    /// <summary>
    /// Places the game loading view while it is hidden, so it shows where it will stay: over the strip's row when there
    /// is no strip (a load from the lone launcher), under the strip when there is one, which other tabs keep using.
    /// While it shows, and fades out over the opened game, it keeps its place: the strip and the workspace that come
    /// with the game appear under it, not move it.
    /// </summary>
    private void PlaceLoadingView()
    {
        if (LoadingView.IsVisible)
            return;
        bool overStrip = !Strip.IsVisible;
        Grid.SetRow(LoadingView, overStrip ? 0 : 1);
        Grid.SetRowSpan(LoadingView, overStrip ? 2 : 1);
    }

    private void TrackBridge()
    {
        // The tabs say the active tab changed when its title does too, as a game or archive opens in it: the same tab
        // then opened something in place, which may fade its start page out.
        bool same = Bridge == bridge;
        if (!same)
        {
            // Another tab: what it shows replaces a start page still fading at once.
            EndFadeOut();
            if (bridge is not null)
                bridge.PropertyChanged -= OnBridgePropertyChanged;
            bridge = Bridge;
            if (bridge is not null)
                bridge.PropertyChanged += OnBridgePropertyChanged;
        }
        RefreshPage(opened: same);
        RefreshStrip();
    }

    private void OnBridgePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ExplorerViewModel.HasWorkspace))
        {
            RefreshPage(opened: true);
            RefreshStrip();
        }
        // The file's tab shows one of another kind now.
        else if (e.PropertyName == nameof(ExplorerViewModel.IsTextureTab))
        {
            RefreshPage();
        }
    }

    /// <summary>The Loader: the same component keeps its instance and only rebinds to the new tab.</summary>
    private void RefreshPage(bool opened = false)
    {
        if (bridge is null)
        {
            Show(null);
            return;
        }
        if (bridge.IsFileTab)
        {
            EndFadeOut();
            Control? editor = FileEditor?.Invoke(bridge);
            // The folder it was opened from stays as it is behind it: its place in the list, and its world, streamed and
            // with what was moved in it.
            if (PageHost.Content is WorkspaceView behind)
                behind.SetAside(true);
            else if (PageHost.Content is not null)
                Show(null);
            FileHost.Content = editor;
            return;
        }
        FileHost.Content = null;
        if (bridge.HasWorkspace)
        {
            if (PageHost.Content is not WorkspaceView workspace)
            {
                // Opened from the start page too quickly for the loading view to show, which would have faded out over
                // the workspace: the start page fades out over it instead, rather than vanish.
                if (opened && PageHost.Content is StartPage start && !LoadingView.IsVisible && !Hikari.Motion.Reduced
                    && GameLoadingView.FadeDuration > TimeSpan.Zero && TopLevel.GetTopLevel(this) is { } top)
                {
                    PageHost.Content = null;
                    FadeOut(start, top);
                }
                Show(workspace = new WorkspaceView());
            }
            workspace.DataContext = bridge;
            workspace.SetAside(false);
        }
        else
        {
            EndFadeOut();
            if (PageHost.Content is not StartPage start)
            {
                Show(start = new StartPage());
                start.SettingsRequested += (_, _) => Menu.OpenSettings();
            }
            start.DataContext = bridge;
            start.Tabs = tabs;
        }
    }

    /// <summary>
    /// Fades <paramref name="start"/> out over what replaces it, as the loading view fades out over an opened game: it
    /// keeps what it showed, takes no clicks, and lets go of its view models once it's gone.
    /// </summary>
    private void FadeOut(StartPage start, TopLevel top)
    {
        EndFadeOut();
        LeavingHost.Content = start;
        LeavingHost.Opacity = 1;
        LeavingHost.IsVisible = true;
        // From the next frame, once the workspace under it has been laid out and drawn, so what shows through is never
        // empty.
        top.RequestAnimationFrame(_ =>
        {
            if (LeavingHost.Content != start)
                return;
            LeavingHost.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = GameLoadingView.FadeDuration, Easing = new SineEaseInOut() }];
            LeavingHost.Opacity = 0;
            leavingEnd = DispatcherTimer.RunOnce(EndFadeOut, GameLoadingView.FadeDuration);
        });
    }

    /// <summary>The start page fading out, if any, gone at once.</summary>
    private void EndFadeOut()
    {
        leavingEnd?.Dispose();
        leavingEnd = null;
        if (LeavingHost.Content is not StartPage start)
            return;
        LeavingHost.IsVisible = false;
        LeavingHost.Content = null;
        LeavingHost.Transitions = null;
        LeavingHost.Opacity = 1;
        start.DataContext = null;
        start.Tabs = null;
    }

    /// <summary>The start page fading out over the page that replaced it; null once it's gone. For tests.</summary>
    internal StartPage? Leaving => LeavingHost.Content as StartPage;

    /// <summary>
    /// Replaces the page. The old one lets go of its view models, so its views drop their
    /// subscriptions and the bridge does not keep the discarded tree alive.
    /// </summary>
    private void Show(Control? page)
    {
        if (PageHost.Content is Control old)
        {
            old.DataContext = null;
            if (old is StartPage start)
                start.Tabs = null;
        }
        PageHost.Content = page;
        // The start page takes the whole screen, the strip over its top when there is one; a workspace starts under it.
        bool launcher = page is StartPage;
        Grid.SetRow(Pages, launcher ? 0 : 1);
        Grid.SetRowSpan(Pages, launcher ? 2 : 1);
    }
}
