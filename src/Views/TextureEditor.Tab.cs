using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using HikariHopper.ViewModels;

namespace HikariHopper.Views;

// The editor as the page of a texture dictionary's own tab: the tab's toolbar on top, with the preview's tools, the
// folder's other dictionaries on the left, and the window's File and Edit menus instead of its own.
public partial class TextureEditor
{
    // The list's width is one for every tab, as its being shown is.
    private static double folderListWidth = FolderPanel.PreferredWidth;

    private readonly ExplorerViewModel? fileTab;
    private TopLevel? window;

    /// <summary>Whether it is the page of a dictionary's own tab, rather than a modal.</summary>
    public bool InTab => fileTab is not null;

    private void ShowInTab(ExplorerViewModel tab)
    {
        Card.Background = Ui.Theme.WindowBg;
        Card.CornerRadius = default;
        Card.BoxShadow = default;
        CardClip.Radius = 0;
        CardOutline.IsVisible = Header.IsVisible = MenuRow.IsVisible = false;
        TabBar.IsVisible = true;
        TabBar.DataContext = FolderFiles.DataContext = tab;
        TexturePreviewToolbar tools = Preview.DetachToolbar();
        tools.DataContext = viewModel;
        TabBar.ToolsHost.Content = tools;
        StatusBar.ShowInTab(tab);
        Sides.Margin = WorkspaceView.PanelMargin;
        BodyFrame.CornerRadius = Ui.Theme.PanelCorner;
        BodyFrame.Background = Ui.Theme.AppBg;
        Rail.ShowFolderRequested += (_, _) => tab.SetFoldersVisible(true);
        tab.PropertyChanged += OnFileTabChanged;
        RefreshFolderList();
    }

    /// <summary>The list of the folder's dictionaries, while it is shown.</summary>
    internal FolderFileList? FolderList => FolderFrame.IsVisible ? FolderFiles : null;

    internal TextureTabBar Toolbar => TabBar;

    private void OnFileTabChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ExplorerViewModel.FoldersVisible))
            RefreshFolderList();
    }

    private void RefreshFolderList()
    {
        bool shown = fileTab?.FoldersVisible == true;
        KeepFolderListWidth();
        FolderFrame.IsVisible = FolderHandle.IsVisible = shown;
        ColumnDefinition list = Sides.ColumnDefinitions[0];
        list.MinWidth = shown ? FolderPanel.MinimumWidth : 0;
        list.Width = new GridLength(shown ? folderListWidth : 0);
        Sides.ColumnDefinitions[1].Width = new GridLength(shown ? Ui.Theme.PanelGutter : 0);
        Rail.FolderButtonVisible = InTab && !shown;
    }

    private void KeepFolderListWidth()
    {
        if (FolderFrame.IsVisible && FolderFrame.Bounds.Width > 0)
            folderListWidth = Sides.ColumnDefinitions[0].Width.Value;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (!InTab)
            return;
        // Shown or hidden, or resized, from another file's tab meanwhile.
        FolderFrame.IsVisible = false;
        RefreshFolderList();
        // The page's keys work wherever the focus is, as a folder's do.
        window = TopLevel.GetTopLevel(this);
        window?.AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
        Dispatcher.UIThread.Post(() =>
        {
            if (window is not null)
                Focus();
        }, DispatcherPriority.Loaded);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (!InTab)
            return;
        KeepFolderListWidth();
        window?.RemoveHandler(KeyDownEvent, OnWindowKeyDown);
        window = null;
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || window is null || ModalOverlay.IsOpen(window))
            return;
        if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None)
        {
            // A dialog takes its own.
            if (DialogLayer.HasDialogs)
                return;
            if (!Controls.RetroMenu.CloseLastOpen(window))
                ((IModalContent)this).RequestClose();
            e.Handled = true;
            return;
        }
        ShortcutKeyDown(sender, e);
    }
}
