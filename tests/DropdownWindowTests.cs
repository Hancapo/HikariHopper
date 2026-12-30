using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using HikariHopper.Views.Controls;

namespace HikariHopper.Tests;

public sealed class DropdownWindowTests
{
    [AvaloniaFact]
    public void What_a_menu_item_gave_the_keyboard_to_keeps_it()
    {
        var owned = new Button { Content = "rows" };
        var field = new TextBox();
        var window = new Window { Width = 400, Height = 300, Content = new StackPanel { Children = { owned, field } } };
        window.Show();
        owned.Focus();
        DropdownWindow menu = DropdownWindow.OpenAt(owned, new Point(5, 5), new Button { Content = "Rename…" })!;
        TestWait.Pump(20);

        // The item opened a field for typing: the keyboard stays there.
        menu.Close();
        window.Activate();
        field.Focus();
        TestWait.Pump(50);
        Assert.True(field.IsFocused);
        Assert.False(owned.IsFocused);
        window.Close();
    }

    [AvaloniaFact]
    public void A_dialog_asked_for_in_a_menu_belongs_to_the_window_under_it()
    {
        var anchor = new Button { Content = "File" };
        var window = new Window { Width = 400, Height = 300, Content = anchor };
        window.Show();
        var item = new Button { Content = "Open" };
        DropdownWindow menu = DropdownWindow.OpenAt(anchor, new Point(5, 5), item)!;
        TestWait.Pump(20);
        DropdownWindow submenu = DropdownWindow.OpenAt(item, new Point(5, 5), new Button { Content = "Folder…" })!;
        Assert.Same(window, DropdownWindow.Lasting(submenu));
        Assert.Same(window, DropdownWindow.Lasting(menu));
        Assert.Same(window, DropdownWindow.Lasting(window));
        Assert.Null(DropdownWindow.Lasting(null));
        window.Close();
    }

    [Theory]
    [InlineData(100, 100)]
    [InlineData(790, 790)]
    [InlineData(791, 591)]
    [InlineData(990, 790)]
    public void A_context_menu_opens_after_the_pointer_or_before_it_where_the_screen_ends(int at, int starts) =>
        Assert.Equal(starts, DropdownWindow.Within(at, 200, 0, 990));

    [Fact]
    public void A_context_menu_with_no_room_on_either_side_stays_on_the_screen() =>
        Assert.Equal((90, 0), (DropdownWindow.Within(150, 200, 0, 290), DropdownWindow.Within(150, 400, 0, 290)));
}
