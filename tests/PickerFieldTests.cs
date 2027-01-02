using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Hikari;

namespace HikariHopper.Tests;

public class PickerFieldTests
{
    [AvaloniaTheory]
    [InlineData(PhysicalKey.Enter)]
    [InlineData(PhysicalKey.Space)]
    [InlineData(PhysicalKey.ArrowDown)]
    [InlineData(PhysicalKey.F4)]
    public void It_opens_and_is_chosen_from_with_the_keyboard(PhysicalKey opens)
    {
        int picked = -1;
        var field = new PickerField { Options = [new("Box"), new("Sphere"), new("Capsule")], Text = "Box" };
        field.Picked += at => picked = at;
        var window = new Window { Width = 300, Height = 200, Content = field };
        window.Show();
        Assert.True(field.Focus());
        window.KeyPressQwerty(opens, RawInputModifiers.None);
        TestWait.Pump(50);
        Assert.True(field.IsOpen);
        var list = (DropdownWindow)TopLevel.GetTopLevel(field.List)!;
        list.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
        list.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Assert.Equal((1, false), (picked, field.IsOpen));
        window.Close();
    }

    [AvaloniaFact]
    public void One_to_look_at_takes_no_keyboard()
    {
        var field = new PickerField { Text = "Box" };
        var window = new Window { Width = 300, Height = 200, Content = field };
        window.Show();
        Assert.False(field.Focus());
        window.Close();
    }
}
