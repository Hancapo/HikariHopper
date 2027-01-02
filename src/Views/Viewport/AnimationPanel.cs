using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Hikari;
using HikariHopper.Rendering.Animation;

namespace HikariHopper.Views;

/// <summary>
/// What a dictionary of animation clips animates, beside the 3D view: its objects, each with its picture, whether its bones
/// or its textures move, and for how long. A click plays one, a second opens its model in a tab of its own. One that
/// animates no object lists its clips.
/// </summary>
internal sealed class AnimationPanel : UserControl
{
    internal const double ObjectHeight = 41, ClipHeight = Hikari.Theme.PanelRowHeight;

    private readonly FilterBar bar = new("Filter") { Margin = new Thickness(8, 8, 8, 6) };
    private readonly PanelList list = new("Objects", () => new AnimationRow());

    private AnimationLine[] lines = [];
    private IReadOnlyList<AnimationLine> shown = [];

    public AnimationPanel()
    {
        Background = Hikari.Theme.SidebarBg;
        AutomationProperties.SetName(this, "Objects");
        // The scroll bar is over the lengths at the right otherwise.
        list.Items.Margin = new Thickness(4, 0, 10, 0);
        DockPanel.SetDock(bar, Dock.Top);
        Content = new DockPanel { Children = { bar, list } };
        bar.Typed += _ => Find();
        bar.Entered += () =>
        {
            if (shown.Count == 0)
                return;
            list.Items.Focus();
            Pick(shown.Contains(Picked) ? Picked : shown[0]);
        };
        Show(null);
    }

    internal FlatTextField Filter => bar.Field;

    /// <summary>The object played; none for a dictionary without.</summary>
    public AnimationLine? Picked { get; private set; }

    /// <summary>Another object is to be played.</summary>
    public event Action<AnimatedObject>? ObjectPicked;

    /// <summary>An object's model is asked for, by a second click.</summary>
    public event Action<AnimatedObject>? OpenRequested;

    /// <summary>What it lists, the filter applied; for tests.</summary>
    internal IReadOnlyList<AnimationLine> Lines => shown;

    /// <summary>The rows drawn; for tests.</summary>
    internal IEnumerable<AnimationRow> Rows => list.Rows.OfType<AnimationRow>();

    /// <summary>Lists what a dictionary animates; nothing while it's read.</summary>
    public void Show(AnimationContents? contents)
    {
        Picked = null;
        lines = contents is null ? []
            : contents.Objects.Count > 0 ? [.. contents.Objects.Select(item => new AnimationLine(item.Name, item.Animation.Duration, item))]
            : [.. contents.Clips.Select(clip => new AnimationLine(clip.Name, clip.Seconds, null))];
        string kind = contents is { Objects.Count: 0 } ? "clip" : "object";
        bar.Says = lines.Length == 0 ? "Filter" : $"Filter {lines.Length.ToString("N0", CultureInfo.InvariantCulture)} {kind}{(lines.Length == 1 ? "" : "s")}";
        Filter.Text = "";
        Find();
    }

    private void Find()
    {
        string text = (Filter.Text ?? "").Trim();
        shown = text.Length == 0 ? lines : [.. lines.Where(line => line.Name.Contains(text, StringComparison.OrdinalIgnoreCase))];
        list.Source = shown;
        list.None = shown.Count == 0 && lines.Length > 0 ? "Nothing matches" : "";
    }

    /// <summary>Plays an object, as a click on its row does.</summary>
    internal void Pick(AnimationLine? line)
    {
        if (line?.Item is not { } item || line == Picked)
            return;
        Picked = line;
        foreach (AnimationRow row in Rows)
            row.Refresh();
        if (shown.ToList().IndexOf(line) is >= 0 and var at)
            list.Items.ScrollIntoView(at);
        ObjectPicked?.Invoke(item);
    }

    /// <summary>A picture of the object at a place in the dictionary's.</summary>
    internal void ShowPicture(int index, Bitmap picture)
    {
        if (index >= lines.Length)
            return;
        lines[index].Picture = picture;
        foreach (AnimationRow row in Rows)
            if (row.DataContext == lines[index])
                row.Refresh();
    }

    internal void Click(AnimationLine line, bool twice)
    {
        list.Items.Focus();
        if (!twice)
            Pick(line);
        else if (line.Item is { } item)
            OpenRequested?.Invoke(item);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.Source is TextBox)
            return;
        int at = Picked is null ? -1 : shown.ToList().IndexOf(Picked);
        switch (e.Key, e.KeyModifiers)
        {
            case (Key.F, KeyModifiers.Control):
                Filter.Focus();
                Filter.SelectAll();
                break;
            case (Key.Up, KeyModifiers.None) when shown.Count > 0:
                Pick(shown[Math.Max(0, at - 1)]);
                break;
            case (Key.Down, KeyModifiers.None) when shown.Count > 0:
                Pick(shown[Math.Min(shown.Count - 1, at + 1)]);
                break;
            case (Key.Home, KeyModifiers.None) when shown.Count > 0:
                Pick(shown[0]);
                break;
            case (Key.End, KeyModifiers.None) when shown.Count > 0:
                Pick(shown[^1]);
                break;
            case (Key.Enter, KeyModifiers.None) when Picked is { Item: { } item }:
                OpenRequested?.Invoke(item);
                break;
            default:
                return;
        }
        e.Handled = true;
    }
}

/// <summary>A line of an <see cref="AnimationPanel"/>: an object, or a clip of a dictionary that animates none.</summary>
internal sealed class AnimationLine(string name, float seconds, AnimatedObject? item)
{
    public string Name { get; } = name;

    public string Length { get; } = string.Create(CultureInfo.InvariantCulture, $"{seconds:0.0} s");

    public AnimatedObject? Item { get; } = item;

    public Bitmap? Picture { get; set; }
}

/// <summary>A row of an <see cref="AnimationPanel"/>.</summary>
internal sealed class AnimationRow : Border
{
    private readonly Image picture = new() { Stretch = Stretch.Uniform };
    private readonly LucideIcon waiting = new() { IconName = "box", Width = 14, Height = 14, Weight = 1.5, Stroke = Hikari.Theme.InkAsset };
    private readonly LucideIcon bones = Mark("bone", "Bone Animation"), textures = Mark("image", "UV Animation");
    private readonly TextBlock name = new() { FontFamily = Hikari.Theme.MonoFont, FontSize = Hikari.Theme.SmallFontSize, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
    private readonly TextBlock length = new()
    {
        FontFamily = Hikari.Theme.MonoFont, FontSize = Hikari.Theme.SmallFontSize, Foreground = Hikari.Theme.TextDim, MinWidth = 44, TextAlignment = TextAlignment.Right,
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
    };
    private readonly Border well;

    public AnimationRow()
    {
        Padding = new Thickness(3, 0, 7, 0);
        BorderThickness = new Thickness(1);
        CornerRadius = Hikari.Theme.ItemCorner;
        well = new Border
        {
            Width = 33, Height = 33, CornerRadius = Hikari.Theme.InnerCorner, ClipToBounds = true, Background = Hikari.Theme.InsetBg, Margin = new Thickness(0, 0, 9, 0),
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, Child = new Panel { Children = { waiting, picture } },
        };
        foreach (Control right in new Control[] { length, textures, bones })
            DockPanel.SetDock(right, Dock.Right);
        DockPanel.SetDock(well, Dock.Left);
        Child = new DockPanel { Children = { well, length, textures, bones, name } };
        PointerPressed += (_, e) =>
        {
            if (DataContext is not AnimationLine line || this.FindAncestorOfType<AnimationPanel>() is not { } panel || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                return;
            panel.Click(line, e.ClickCount == 2);
            e.Handled = true;
        };
    }

    private static LucideIcon Mark(string icon, string says)
    {
        var mark = new LucideIcon { IconName = icon, Width = 13, Height = 13, Weight = 1.4, Stroke = Hikari.Theme.TextDim, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
        ThemedToolTip.Set(mark, says);
        return mark;
    }

    /// <summary>What it says; for tests.</summary>
    internal (string Name, bool Bones, bool Textures, string Length) Said => (name.Text ?? "", bones.IsVisible, textures.IsVisible, length.Text ?? "");

    /// <summary>Whether it's the one played.</summary>
    internal bool Marked => DataContext is AnimationLine line && this.FindAncestorOfType<AnimationPanel>()?.Picked == line;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Refresh();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Refresh();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsPointerOverProperty)
            Refresh();
    }

    internal void Refresh()
    {
        if (DataContext is not AnimationLine line)
            return;
        bool item = line.Item is not null, marked = Marked;
        Height = item ? AnimationPanel.ObjectHeight : AnimationPanel.ClipHeight;
        (name.Text, length.Text) = (line.Name, line.Length);
        well.IsVisible = item;
        name.Margin = new Thickness(item ? 0 : 6, 0, 0, 0);
        picture.Source = line.Picture;
        waiting.IsVisible = line.Picture is null;
        bones.IsVisible = line.Item?.Animation.Bones is not null;
        textures.IsVisible = line.Item?.Animation.Textures.Count > 0;
        name.Foreground = marked ? Hikari.Theme.Text : Hikari.Theme.TextRow;
        Background = marked ? Hikari.Theme.SelectionWash : item && IsPointerOver ? Hikari.Theme.HoverChrome : Brushes.Transparent;
        BorderBrush = marked ? Hikari.Theme.SelectionRing : Brushes.Transparent;
        AutomationProperties.SetName(this, line.Name);
    }
}
