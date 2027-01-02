using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Hikari;

namespace HikariHopper.Tests;

/// <summary>A menu in a window of its own, from the keyboard: as the app's other menus are.</summary>
public class MenuRowsTests
{
    [AvaloniaFact]
    public void The_arrows_move_through_it_and_Enter_picks()
    {
        var picked = new List<string>();
        var (window, menu) = Open(picked);
        Press(menu, PhysicalKey.ArrowDown);
        Assert.Equal("Open", menu.Rows!.Current!.Text);
        // What's off is passed over, and the end goes round to the start.
        Press(menu, PhysicalKey.ArrowDown);
        Assert.Equal("Copy", menu.Rows.Current!.Text);
        Press(menu, PhysicalKey.ArrowDown);
        Assert.Equal("Open", menu.Rows.Current!.Text);
        Press(menu, PhysicalKey.ArrowUp);
        Assert.Equal("Copy", menu.Rows.Current!.Text);
        Press(menu, PhysicalKey.Home);
        Press(menu, PhysicalKey.Enter);
        Assert.Equal(["Open"], picked);
        Assert.False(menu.IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void Right_goes_into_a_submenu_and_Left_back()
    {
        var picked = new List<string>();
        var (window, menu) = Open(picked);
        Press(menu, PhysicalKey.End);
        Press(menu, PhysicalKey.ArrowRight);
        DropdownWindow submenu = menu.Beside!;
        Assert.Equal("Name", submenu.Rows!.Current!.Text);
        Press(menu, PhysicalKey.ArrowDown);
        Assert.Equal("Path", submenu.Rows.Current!.Text);
        Press(menu, PhysicalKey.ArrowLeft);
        Assert.Null(menu.Beside);
        Assert.Equal(("Copy", true), (menu.Rows!.Current!.Text, menu.IsVisible));
        // Enter opens it too, and picking in it closes both.
        Press(menu, PhysicalKey.Enter);
        Press(menu, PhysicalKey.Enter);
        Assert.Equal(["Name"], picked);
        Assert.False(menu.IsVisible);
        window.Close();
    }

    private static void Press(DropdownWindow menu, PhysicalKey key)
    {
        menu.KeyPressQwerty(key, RawInputModifiers.None);
        TestWait.Pump(20);
    }

    private static (Window, DropdownWindow) Open(List<string> picked)
    {
        var anchor = new Border { Width = 20, Height = 20 };
        var window = new Window { Width = 400, Height = 300, Content = anchor };
        window.Show();
        var rows = new MenuRows();
        rows.Item("folder-open", "Open", () => picked.Add("Open"));
        rows.Item("trash-2", "Delete", () => picked.Add("Delete"), "Del", enabled: false);
        rows.Separator();
        rows.Submenu("copy", "Copy", copies =>
        {
            copies.Item("copy", "Name", () => picked.Add("Name"));
            copies.Item("copy", "Path", () => picked.Add("Path"));
        });
        DropdownWindow menu = DropdownWindow.OpenAt(anchor, new Point(5, 5), rows)!;
        TestWait.Pump(50);
        return (window, menu);
    }
}
