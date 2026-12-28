using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using HikariHopper.Core;
using HikariHopper.Views;
using HikariHopper.Views.Controls;

namespace HikariHopper.Tests;

public sealed class ToolTipTests
{
    private static string? Hover(Control control)
    {
        var top = TopLevel.GetTopLevel(control)!;
        top.MouseMove(new Point(0, 0));
        top.MouseMove(control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), top)!.Value);
        TestWait.Pump(1000);
        return WindowToolTip.ShownText;
    }

    [AvaloniaFact]
    public void The_worlds_tools_say_what_they_do_when_pointed_at()
    {
        // The toolbar as it floats over the view: in a window no bigger than itself, where a tooltip in it had no room.
        var toolbar = new WorldToolbar();
        var panel = new ObjectProperties();
        panel.Show(new ObjectSheet("bench", "in area", new Dictionary<ObjectField, float>()) { InMap = true });
        var tools = new Window { SizeToContent = SizeToContent.WidthAndHeight, Content = new StackPanel { Children = { toolbar.Tools, toolbar, toolbar.Camera } } };
        var window = new Window { Width = 400, Height = 600, Content = panel };
        tools.Show();
        window.Show();
        TestWait.Settle();
        Assert.Equal("Move", Hover(toolbar.ToolButton(WorldTool.Move)));
        toolbar.Place.IsEnabled = false;
        Assert.Equal("Move with the pointer", Hover(toolbar.Place));
        Assert.StartsWith("Go to it", Hover(panel.Frame));
        Assert.StartsWith("Duplicate", Hover(panel.Copy));
        Assert.StartsWith("Delete", Hover(panel.Delete));
        tools.Close();
        window.Close();
    }

    [AvaloniaFact]
    public void An_icon_with_no_tooltip_of_its_own_says_its_name()
    {
        var button = new ChromeToolButton { IconKind = "refresh" };
        AutomationProperties.SetName(button, "Refresh");
        Assert.Equal("Refresh", WindowToolTip.TextOf(ToolTip.GetTip(button)));
        AutomationProperties.SetName(button, "Reload");
        Assert.Equal("Reload", WindowToolTip.TextOf(ToolTip.GetTip(button)));
        ThemedToolTip.Set(button, "Its own");
        AutomationProperties.SetName(button, "Refresh");
        Assert.Equal("Its own", WindowToolTip.TextOf(ToolTip.GetTip(button)));

        var text = new ChromeToolButton { Text = "Save" };
        AutomationProperties.SetName(text, "Save maps");
        Assert.Null(ToolTip.GetTip(text));
    }
}
