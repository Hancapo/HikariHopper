using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using HikariHopper.Views;
using HikariHopper.Views.Controls;
using static HikariHopper.Gallery.Specimen;
using T = HikariHopper.Ui.Theme;

namespace HikariHopper.Gallery.Pages;

internal static class MenusPage
{
    public static IReadOnlyList<Specimen> Build() =>
    [
        new([typeof(RetroMenu), typeof(RetroMenuItem), typeof(RetroMenuSection), typeof(RetroMenuSeparator)],
            "The menu: icons, keys, sections, submenus, and items that are checked, alone or one of several.",
            Row("OpenUnder", "Hangs from the control that opens it", Opener("Open menu", button => Example().OpenUnder(button, 4))),
            Row("Popup", "At the pointer, as a context menu does", Opener("Open here", button => Example().Popup(button)))),
        new([typeof(RetroMenuFrame)], "The surface a menu is drawn on. Under a menu bar's title its top stays open by the title's width.",
            Row("Alone and under a title", "", Frame(0), Frame(48))),
        new([typeof(ViewerMenuRow), typeof(MenuBar)], "A menu bar whose menus are windows of their own, over a 3D view. MenuBar is what it does with the pointer and the keys: with one menu open, pointing at another title or pressing Left and Right moves to it.",
            Wide(Menus())),
        new([typeof(MenuRowItem)], "A row of a menu that opens in a window of its own (DropdownWindow), as one for a list's rows does.",
            Row("OpenAt and Cascade", "With a submenu beside it", Opener("Open menu of rows", button => DropdownWindow.OpenAt(button, new Point(0, button.Bounds.Height + 4), Rows())))),
        new([typeof(DropdownWindow)], "A window that holds a menu or a panel and closes once something else is clicked. It keeps itself on the screen.",
            Row("OpenUnder", "", Opener("Open panel", button => DropdownWindow.OpenUnder(button, Panel(), 4))),
            Row("OpenAbove", "For a footer's buttons", Opener("Open above", button => DropdownWindow.OpenAbove(button, Panel(), 4)))),
    ];

    private static ChromeToolButton Opener(string text, Action<ChromeToolButton> open)
    {
        var button = new ChromeToolButton { Text = text, Raised = true, Width = 124 };
        button.Click += (_, _) => open(button);
        return button;
    }

    private static RetroMenu Example()
    {
        var open = new RetroMenuItem { Text = "Open", IconName = "folder-open" };
        open.Items.Add(Item("Archive…", "file-archive", "Ctrl+Shift+O"));
        open.Items.Add(Item("Folder…", "folder", "Ctrl+Shift+D"));
        RetroMenuItem off = Item("Paste", "clipboard-paste", "Ctrl+V");
        off.IsEnabled = false;
        var menu = new RetroMenu();
        foreach (Control each in (Control[])[open, Item("Copy", "copy", "Ctrl+C"), off, new RetroMenuSeparator(), new RetroMenuSection { Text = "VIEW" },
            Checked("List view", true, true), Checked("Grid view", false, true), new RetroMenuSeparator(), Checked("Folders pane", true, false)])
            menu.Items.Add(each);
        return menu;
    }

    private static RetroMenuItem Item(string text, string icon, string keys)
    {
        var item = new RetroMenuItem { Text = text, IconName = icon, ShortcutText = keys };
        item.Triggered += (_, _) => Events.Say($"RetroMenuItem.Triggered  {text}");
        return item;
    }

    private static RetroMenuItem Checked(string text, bool on, bool alone)
    {
        var item = new RetroMenuItem { Text = text, Checkable = true, AutoExclusive = alone, IsChecked = on };
        item.Toggled += (_, _) => Events.Say($"RetroMenuItem.Toggled  {text} = {item.IsChecked}");
        return item;
    }

    private static Panel Frame(double connection) => new() { Width = 110, Height = 56, Children = { new RetroMenuFrame { ConnectionWidth = connection } } };

    /// <summary>A small menu bar.</summary>
    internal static ViewerMenuRow Menus()
    {
        static ViewerMenuRow.Item Item(string text, string keys, bool can = true) => new(text, keys, () => Events.Say($"ViewerMenuRow.Item  {text}"), () => can);
        return new ViewerMenuRow(
            ("File", [Item("Save", "Ctrl+S"), Item("Save as…", "Ctrl+Shift+S"), null, Item("Close", "Ctrl+W")]),
            ("Edit", [Item("Undo", "Ctrl+Z"), Item("Redo", "Ctrl+Y", false)]),
            ("View", [Item("Frame the model", "F"), Item("Skeleton", "B")]));
    }

    private static StackPanel Rows()
    {
        static MenuRowItem Item(string icon, string text, string keys = "", Avalonia.Media.IBrush? ink = null)
        {
            var item = new MenuRowItem(icon, text, keys, ink: ink);
            item.Triggered += () =>
            {
                Events.Say($"MenuRowItem.Triggered  {text}");
                (TopLevel.GetTopLevel(item) as Window)?.Close();
            };
            return item;
        }
        MenuRowItem off = Item("trash-2", "Delete", "Del"), more = new("package", "Add", "", opens: true);
        off.IsEnabled = false;
        var rows = new StackPanel { Width = T.MenuWidth, Margin = T.MenuInset, Children = { Item("copy", "Copy name", "Ctrl+C"), more, off } };
        DropdownWindow.Cascade(rows, more, () => new StackPanel { Width = 160, Margin = T.MenuInset, Children = { Item("box", "Model", ink: T.InkModel), Item("image", "Textures", ink: T.InkTextures) } });
        return rows;
    }

    private static StackPanel Panel() => new()
    {
        Width = 220, Margin = new Thickness(14, 12), Spacing = 8, Orientation = Orientation.Vertical,
        Children = { InspectorParts.Text("Anything can go in it."), new SquareCheckBox { Text = "Show names", IsChecked = true }, new ThinProgress { Value = .4 } },
    };
}
