using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Hikari;

/// <summary>What a question has in its sheet: its icon, the question, a line on what comes of it, and under them what it's about.</summary>
public sealed class QuestionBody : StackPanel
{
    private readonly LucideIcon icon = new() { Width = 24, Height = 24, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock question = new() { FontWeight = FontWeight.Bold, Foreground = Hikari.Theme.Text, FontFamily = Hikari.Theme.UiFont, FontSize = Hikari.Theme.FontSize, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock detail = new() { Foreground = Hikari.Theme.TextDim, FontFamily = Hikari.Theme.UiFont, FontSize = Hikari.Theme.FontSize, TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private Control? about;

    public QuestionBody()
    {
        Spacing = 12;
        DockPanel.SetDock(icon, Dock.Left);
        Children.Add(new DockPanel
        {
            // As tall as the icon at least, so a question of one line is in its middle.
            Children = { icon, new StackPanel { Spacing = 6, VerticalAlignment = VerticalAlignment.Center, Children = { question, detail } } },
        });
    }

    /// <summary>Its Lucide icon: what it's about or what is done to it.</summary>
    public string Icon
    {
        get => icon.IconName;
        set => icon.IconName = value;
    }

    /// <summary>The icon's colour: a file's by its kind, <see cref="Hikari.Theme.Error"/> for what can't be undone.</summary>
    public IBrush Ink
    {
        get => icon.Stroke;
        set => icon.Stroke = value;
    }

    public string Question
    {
        get => question.Text ?? "";
        set => question.Text = value;
    }

    /// <summary>What comes of it, where the question doesn't say; "" for nothing.</summary>
    public string Detail
    {
        get => detail.Text ?? "";
        set => (detail.Text, detail.IsVisible) = (value, value.Length > 0);
    }

    /// <summary>What it's about: a list, in a well.</summary>
    public Control? About
    {
        get => about;
        set
        {
            if (about is not null)
                Children.Remove(about);
            if ((about = value) is not null)
                Children.Add(about);
        }
    }

    /// <summary>A sunken list to have under a question; past <paramref name="most"/> pixels it scrolls.</summary>
    public static Border Well(Panel rows, double most = double.PositiveInfinity)
    {
        ScrollViewer scroller = QuietScrollBar.In(new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, MaxHeight = most, Content = rows });
        SmoothScrolling.Attach(scroller);
        return new Border { Padding = new Thickness(4), Background = Hikari.Theme.InsetBg, CornerRadius = Hikari.Theme.ControlCorner, Child = scroller };
    }
}

/// <summary>
/// A sheet that asks something: an icon, the question, and a line on what comes of it where that isn't plain, over the
/// buttons that answer it. What it's about, when that is several things, is listed under the question.
/// </summary>
public class QuestionSheet : DialogSheet
{
    public QuestionSheet() => Body = Words;

    /// <summary>What it asks.</summary>
    public QuestionBody Words { get; } = new();
}
