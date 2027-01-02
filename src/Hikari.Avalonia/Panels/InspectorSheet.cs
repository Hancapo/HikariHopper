using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Hikari;

/// <summary>
/// What the Inspector shows of one thing: over a line, its icon, its name, what it is or where, and what can be done to
/// it; under it, scrolling, what it has. That is made of <see cref="InspectorParts"/> and <see cref="InspectorFold"/>s.
/// </summary>
internal class InspectorSheet : DockPanel
{
    private readonly TextBlock title = InspectorParts.Line(Hikari.Theme.MonoFont, Hikari.Theme.FontSize, Hikari.Theme.Text, FontWeight.Bold);
    private readonly TextBlock where = InspectorParts.Line(Hikari.Theme.MonoFont, Hikari.Theme.SmallFontSize, Hikari.Theme.TextDim);
    private readonly LucideIcon mark;
    private readonly StackPanel tools = new() { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 2, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };

    /// <param name="icon">Its Lucide icon, in the ink of its kind.</param>
    /// <param name="title">Its name, when it's always the same.</param>
    /// <param name="where">What it is, when that's always the same.</param>
    public InspectorSheet(string icon, IBrush ink, string title = "", string where = "")
    {
        mark = InspectorParts.Icon(icon, 15);
        mark.Margin = new Thickness(0, 0, 10, 0);
        Mark(icon, ink);
        this.title.Text = title;
        Where = where;
        SetDock(mark, Dock.Left);
        SetDock(tools, Dock.Right);
        Children.Add(new Border
        {
            [DockProperty] = Dock.Top, Height = InspectorParts.HeaderHeight, Padding = new Thickness(14, 0, 8, 0), BorderBrush = Hikari.Theme.BorderHard, BorderThickness = new Thickness(0, 0, 0, 1),
            Child = new DockPanel
            {
                Children =
                {
                    mark, tools,
                    new StackPanel { Spacing = 2, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), Children = { this.title, this.where } },
                },
            },
        });
        Children.Add(InspectorParts.Scroller(Body));
    }

    /// <summary>What it has, under its name.</summary>
    public StackPanel Body { get; } = new();

    /// <summary>Its name, in full on a tooltip too.</summary>
    public string Title
    {
        get => title.Text ?? "";
        set
        {
            title.Text = value;
            ThemedToolTip.Set(title, value);
        }
    }

    /// <summary>What it is or where, under its name; "" for nothing.</summary>
    public string Where
    {
        get => where.Text ?? "";
        set => (where.Text, where.IsVisible) = (value, value.Length > 0);
    }

    /// <summary>Gives it another icon.</summary>
    public void Mark(string icon, IBrush ink) => (mark.IconName, mark.Stroke) = (icon, ink);

    /// <summary>Adds a button of what can be done to it, at the right of its name.</summary>
    public ChromeToolButton Tool(string icon, string says, Action click)
    {
        ChromeToolButton button = InspectorParts.Button(says, click);
        tools.Children.Add(InspectorParts.With(button, icon));
        return button;
    }

    /// <summary>Gives a button of its another icon, and says what it does now.</summary>
    public static void Retool(ChromeToolButton button, string icon, string says)
    {
        ((Panel)button.Parent!).Children.OfType<LucideIcon>().Single().IconName = icon;
        ThemedToolTip.Set(button, says);
        Avalonia.Automation.AutomationProperties.SetName(button, says);
    }
}
