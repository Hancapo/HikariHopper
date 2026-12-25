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
    private readonly ExplorerViewModel? fileTab;
    private TopLevel? window;
    private FolderListSide? folderSide;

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
        TabBar.DataContext = tab;
        TexturePreviewToolbar tools = Preview.DetachToolbar();
        tools.DataContext = viewModel;
        TabBar.ToolsHost.Content = tools;
        StatusBar.ShowInTab(tab);
        Sides.Margin = WorkspaceView.PanelMargin;
        BodyFrame.CornerRadius = Ui.Theme.PanelCorner;
        BodyFrame.Background = Ui.Theme.AppBg;
        Rail.ShowFolderRequested += (_, _) => tab.SetFoldersVisible(true);
        // As the list slides shut, the button that brings it back comes out, and the other way round.
        folderSide = new FolderListSide(tab, Sides, FolderFrame, FolderFiles, FolderHandle, shown => Rail.ShowFolderButton(1 - shown));
    }

    /// <summary>The list of the folder's dictionaries, while it is shown.</summary>
    internal FolderFileList? FolderList => folderSide?.List;

    internal FileTabBar Toolbar => TabBar;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (!InTab)
            return;
        folderSide?.Enter();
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
        folderSide?.Leave();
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
