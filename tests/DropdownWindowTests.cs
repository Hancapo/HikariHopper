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
}
