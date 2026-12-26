using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using HikariHopper.ViewModels;
using HikariHopper.Views.Controls;

namespace HikariHopper.Views;

public partial class FolderPanel
{
    internal RetroMenu? LocationMenu { get; private set; }

    private void RefreshBookmarks()
    {
        var items = Bridge?.Bookmarks ?? [];
        bool added = items.Count > BookmarkList.ItemCount;
        BookmarkGroup.IsVisible = items.Count > 0;
        BookmarkCount.Text = items.Count.ToString();
        BookmarkList.ItemsSource = items;
        if (added)
        {
            ExpandBookmarks(true);
            Dispatcher.UIThread.Post(() => BookmarkList.ScrollIntoView(items.Count - 1), DispatcherPriority.Loaded);
        }
    }

    private void ExpandBookmarks(bool expand)
    {
        BookmarkScroll.IsVisible = expand;
        BookmarksChevron.Kind = expand ? "caretDown" : "chevron";
        AutomationProperties.SetName(BookmarksToggle, expand ? "Collapse bookmarks" : "Expand bookmarks");
        ThemedToolTip.Set(BookmarksToggle, expand ? "Collapse bookmarks" : "Expand bookmarks");
    }

    private void BookmarkReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (sender is not Border { DataContext: ExplorerBookmark item } row || IsEditing(row)
            || !new Rect(row.Bounds.Size).Contains(e.GetPosition(row)))
            return;
        if (e.InitialPressMouseButton == MouseButton.Right)
            OpenLocationMenu(row, e.GetPosition(row), item.Address);
        else if (e.InitialPressMouseButton is MouseButton.Left or MouseButton.Middle)
        {
            row.Focus(NavigationMethod.Pointer);
            Bridge?.OpenLocation(item.Address, e.InitialPressMouseButton == MouseButton.Middle || e.KeyModifiers.HasFlag(KeyModifiers.Control));
        }
        e.Handled = true;
    }

    private void BookmarkKeyDown(object? sender, KeyEventArgs e)
    {
        if (sender is not Border { DataContext: ExplorerBookmark item } row || IsEditing(row))
            return;
        switch (e.Key)
        {
            case Key.Enter:
            case Key.Space:
                Bridge?.OpenLocation(item.Address, e.KeyModifiers.HasFlag(KeyModifiers.Control));
                break;
            case Key.F2:
                Rename(row, item);
                break;
            case Key.Apps:
            case Key.F10 when e.KeyModifiers.HasFlag(KeyModifiers.Shift):
                OpenLocationMenu(row, new Point(45, row.Bounds.Height), item.Address);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    internal void OpenLocationMenu(Control anchor, Point at, string address)
    {
        if (Bridge is not { } model || address.Length == 0)
            return;
        var menu = new RetroMenu();
        void Add(string label, string icon, Action action, string shortcut = "", bool enabled = true)
        {
            var item = new RetroMenuItem { Text = label, IconName = icon, ShortcutText = shortcut, IsEnabled = enabled };
            item.Triggered += (_, _) => action();
            menu.Items.Add(item);
        }
        Add("Open", "external-link", () => model.OpenLocation(address), enabled: !model.EntryOperationBusy);
        Add("Open in new tab", "copy-plus", () => model.OpenLocation(address, true), enabled: !model.EntryOperationBusy);
        menu.Items.Add(new RetroMenuSeparator());
        if (anchor is Border { DataContext: ExplorerBookmark bookmark } bookmarkRow)
            Add("Rename bookmark…", "pencil", () => Dispatcher.UIThread.Post(() => Rename(bookmarkRow, bookmark)), "F2");
        Add(model.IsBookmarked(address) ? "Remove bookmark" : "Bookmark this location", "bookmark", () => model.ToggleBookmark(address));
        LocationMenu = menu;
        menu.Closed += (_, _) => LocationMenu = null;
        menu.Open(anchor, at.X, at.Y);
    }

    private static bool IsEditing(Border row) => row.Child is Grid grid && grid.Children.OfType<FlatTextField>().Any();

    private void Rename(Border row, ExplorerBookmark bookmark)
    {
        if (Bridge is not { } model || row.Child is not Grid grid || IsEditing(row))
            return;
        var field = new FlatTextField
        {
            Text = bookmark.Label, FontFamily = Ui.Theme.MonoFont, FontSize = Ui.Theme.FontSize,
            Height = 24, MaxLength = 128, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
        };
        AutomationProperties.SetName(field, "Bookmark name");
        Grid.SetColumn(field, 1);
        grid.Children.Add(field);
        field.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                field.Text = bookmark.Label;
                row.Focus();
                e.Handled = true;
            }
        };
        field.EditingFinished += (_, _) =>
        {
            if (grid.Children.Remove(field))
                model.RenameBookmark(bookmark, field.Text ?? "");
        };
        field.Focus();
        field.SelectAll();
    }
}
