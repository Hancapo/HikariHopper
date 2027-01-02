using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Hikari;
using HikariHopper.Core;

namespace HikariHopper.Views;

/// <summary>A line of the project's panel.</summary>
internal abstract record PanelLine;

/// <summary>The project's folder, at the top of what's in it; with none, of the maps open that aren't the project's.</summary>
internal sealed record RootLine(Project? Project) : PanelLine;

/// <summary>One of the maps open, or an object in it.</summary>
internal sealed record MapLine(EditedMap Map, PlacedObject? Object) : PanelLine;

/// <summary>The heading of a kind of thing a map has in it.</summary>
internal sealed record ContentLine(EditedMap Map, MapContent Content) : PanelLine;

/// <summary>Something a map has in it that isn't an object of its.</summary>
internal sealed record PartLine(EditedMap Map, MapPart Part) : PanelLine;

/// <summary>The heading of a kind of file.</summary>
internal sealed record KindLine(ProjectFileKind Kind) : PanelLine;

/// <summary>A file of the project's that isn't a map open.</summary>
internal sealed record FileLine(ProjectFile File) : PanelLine;

/// <summary>Makes the panel's rows, each kind of line's its own, those out of sight used again for others of their kind.</summary>
internal sealed class PanelRows : IRecyclingDataTemplate
{
    public bool Match(object? data) => data is PanelLine;

    public Control? Build(object? param) => Build(param, null);

    public Control? Build(object? data, Control? existing) => data switch
    {
        MapLine => existing as MapRow ?? new MapRow(),
        RootLine or KindLine or ContentLine => existing as HeadingRow ?? new HeadingRow(),
        FileLine => existing as FileRow ?? new FileRow(),
        PartLine => existing as PartRow ?? new PartRow(),
        _ => null,
    };
}

/// <summary>A row of the panel's, for the line that's its DataContext: another takes the place of it as the panel scrolls.</summary>
internal abstract class LineRow : Border
{
    /// <summary>Shows its line as it now is.</summary>
    internal abstract void Refresh();

    protected MapsPanel? Lines => this.FindAncestorOfType<MapsPanel>();

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsPointerOverProperty)
            Refresh();
    }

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
}

/// <summary>A heading: the project's folder, a kind of file or what a map has in it. A click folds or opens it.</summary>
internal sealed class HeadingRow : LineRow
{
    private readonly LucideIcon chevron = new() { Width = 10, Height = 10, Weight = 1.6, Stroke = Hikari.Theme.TextDim, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center };
    private readonly LucideIcon icon = new() { Width = 14, Height = 14, Weight = 1.6, Margin = new Thickness(6, 0, 0, 0), IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock label = new() { FontFamily = Hikari.Theme.UiFont, FontSize = Hikari.Theme.FontSize, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(7, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock count = new() { FontFamily = Hikari.Theme.MonoFont, FontSize = Hikari.Theme.SmallFontSize, Foreground = Hikari.Theme.TextFaint, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };

    public HeadingRow()
    {
        Height = MapsPanel.RowHeight;
        Background = Brushes.Transparent;
        BorderBrush = Hikari.Theme.BorderHard;
        DockPanel.SetDock(chevron, Dock.Left);
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(count, Dock.Right);
        Child = new DockPanel { Children = { chevron, icon, count, label } };
        PointerPressed += (_, e) =>
        {
            if (Line is not { } line || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                return;
            Lines?.Click(line);
            e.Handled = true;
        };
        PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton != MouseButton.Right || Line is not RootLine root || Lines is not { } panel)
                return;
            panel.OpenMenu(root, e.GetPosition(panel));
            e.Handled = true;
        };
    }

    public PanelLine? Line => DataContext as PanelLine;

    internal override void Refresh()
    {
        if (Line is not { } line || Lines is not { } panel)
            return;
        bool lit = IsPointerOver || panel.IsPicked(line);
        (icon.IconName, icon.Stroke, label.Text) = line switch
        {
            RootLine { Project: { } project } => ("folder", Hikari.Theme.Text, project.Name),
            RootLine => ("map", Hikari.Theme.Text, "Outside the project"),
            KindLine kind => (MapsPanel.IconOf(kind.Kind), MapsPanel.InkOf(kind.Kind), MapsPanel.NameOf(kind.Kind)),
            ContentLine content => (MapsPanel.IconOf(content.Content), MapsPanel.InkOf(content.Content), MapsPanel.NameOf(content.Content)),
            _ => ("", Hikari.Theme.Text, ""),
        };
        chevron.IconName = panel.IsOpen(line) ? "chevron-down" : "chevron-right";
        Padding = new Thickness(panel.IndentOf(line), 0, 0, 0);
        // What isn't the project's is set apart from it.
        BorderThickness = new Thickness(0, line is RootLine { Project: null } ? 1 : 0, 0, 0);
        label.FontWeight = line is RootLine ? FontWeight.Bold : FontWeight.Normal;
        label.Foreground = lit || line is RootLine ? Hikari.Theme.Text : Hikari.Theme.TextDim;
        count.Text = line is RootLine ? "" : panel.CountOf(line).ToString("N0", CultureInfo.CurrentCulture);
        AutomationProperties.SetName(this, label.Text);
    }
}

/// <summary>A file of the project's: its name, and its extension where its heading doesn't say it. A click opens it, when it's of a kind that opens.</summary>
internal sealed class FileRow : LineRow
{
    private readonly LucideIcon icon = new() { Width = 13, Height = 13, Weight = 1.6, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock label = new() { FontFamily = Hikari.Theme.MonoFont, FontSize = Hikari.Theme.SmallFontSize, TextTrimming = Hikari.Theme.NameTrimming, Margin = new Thickness(8, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly LucideIcon link = new() { IconName = "link", Width = 12, Height = 12, Weight = 1.6, Stroke = Hikari.Theme.TextDim, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
    private readonly Avalonia.Controls.Shapes.Ellipse dot = new() { Width = 6, Height = 6, Fill = Hikari.Theme.Text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
    private readonly TextBlock extension = new() { FontFamily = Hikari.Theme.MonoFont, FontSize = Hikari.Theme.SmallFontSize, Foreground = Hikari.Theme.TextFaint, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };

    public FileRow()
    {
        Height = MapsPanel.RowHeight;
        BorderThickness = new Thickness(1);
        CornerRadius = Hikari.Theme.ItemCorner;
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(extension, Dock.Right);
        DockPanel.SetDock(link, Dock.Right);
        DockPanel.SetDock(dot, Dock.Right);
        Child = new DockPanel { Children = { icon, extension, link, dot, label } };
        ThemedToolTip.Set(dot, "Not saved");
        PointerPressed += (_, e) =>
        {
            if (Line is not { } line || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                return;
            Lines?.Click(line);
            e.Handled = true;
        };
        PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton != MouseButton.Right || Line is not { } line || Lines is not { } panel)
                return;
            panel.OpenMenu(line, e.GetPosition(panel));
            e.Handled = true;
        };
    }

    public FileLine? Line => DataContext as FileLine;

    /// <summary>Whether it's marked as not saved.</summary>
    internal bool Dotted => dot.IsVisible;

    internal override void Refresh()
    {
        if (Line is not { File: { } file } line)
            return;
        MapsPanel? panel = Lines;
        bool picked = panel?.IsPicked(line) == true, opens = MapsPanel.CanOpen(file);
        string? problem = panel?.Maps?.Project?.Problems.GetValueOrDefault(file.Path);
        Padding = new Thickness((panel?.IndentOf(line) ?? 0) + MapsPanel.Leaf - BorderThickness.Left, 0, 0, 0);
        icon.IconName = file.Kind == ProjectFileKind.Other && !opens ? "file" : MapsPanel.IconOf(file.Kind);
        icon.Stroke = problem is not null ? Hikari.Theme.Error : MapsPanel.InkOf(file.Kind);
        label.Text = file.Name;
        label.Foreground = !opens || problem is not null ? Hikari.Theme.TextDim : picked ? Hikari.Theme.Text : Hikari.Theme.TextRow;
        extension.Text = file.Kind == ProjectFileKind.Other ? file.Extension : "";
        link.IsVisible = file.Outside;
        UnsavedProjectFile? changed = panel?.Maps?.Files.FirstOrDefault(own => string.Equals(own.File.Path, file.Path, StringComparison.OrdinalIgnoreCase));
        dot.IsVisible = changed is not null;
        Tip(changed is { FromGame: true } ? "The game’s: saving puts a copy in the project" : problem is not null ? $"Couldn’t open it: {problem}" : opens ? "" : file.Kind == ProjectFileKind.Archetypes ? "Archetype definitions can’t be edited here yet" : "HikariHopper doesn’t open these files");
        AutomationProperties.SetName(this, ProjectFile.LeafOf(file.Path));
        Background = picked ? Hikari.Theme.SelectionWash : IsPointerOver ? Hikari.Theme.HoverChrome : Brushes.Transparent;
        BorderBrush = picked ? Hikari.Theme.SelectionRing : Brushes.Transparent;
    }

    // Set only as it changes: a row is refreshed under the pointer, its tooltip open.
    private void Tip(string text)
    {
        if (tip == text)
            return;
        tip = text;
        ToolTip.SetTip(this, text.Length > 0 ? ThemedToolTip.Create(text) : null);
    }

    private string tip = "";
}

/// <summary>Something a map has in it: what it's called and how much is in it. A click picks it.</summary>
internal sealed class PartRow : LineRow
{
    private readonly LucideIcon icon = new() { Width = 14, Height = 14, Weight = 1.6, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock label = new() { FontFamily = Hikari.Theme.MonoFont, FontSize = Hikari.Theme.SmallFontSize, TextTrimming = Hikari.Theme.NameTrimming, Margin = new Thickness(8, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock note = new() { FontFamily = Hikari.Theme.MonoFont, FontSize = Hikari.Theme.SmallFontSize, Foreground = Hikari.Theme.TextFaint, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };

    public PartRow()
    {
        Height = MapsPanel.RowHeight;
        BorderThickness = new Thickness(1);
        CornerRadius = Hikari.Theme.ItemCorner;
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(note, Dock.Right);
        Child = new DockPanel { Children = { icon, note, label } };
        PointerPressed += (_, e) =>
        {
            if (Line is not { } line || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                return;
            Lines?.Click(line, twice: e.ClickCount == 2);
            e.Handled = true;
        };
        PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton != MouseButton.Right || Line is not { } line || Lines is not { } panel)
                return;
            panel.OpenMenu(line, e.GetPosition(panel));
            e.Handled = true;
        };
    }

    public PartLine? Line => DataContext as PartLine;

    internal override void Refresh()
    {
        if (Line is not { } line || Lines is not { Maps: { } maps } panel)
            return;
        bool picked = panel.IsPicked(line);
        icon.IconName = MapsPanel.IconOf(line.Part.Content);
        icon.Stroke = MapsPanel.InkOf(line.Part.Content);
        label.Text = maps.NameOf(line.Part);
        label.Foreground = picked ? Hikari.Theme.Text : Hikari.Theme.TextRow;
        note.Text = line.Part.Count?.ToString("N0", CultureInfo.CurrentCulture) ?? "";
        Padding = new Thickness(panel.IndentOf(line) + MapsPanel.Leaf - BorderThickness.Left, 0, 0, 0);
        Background = picked ? Hikari.Theme.SelectionWash : IsPointerOver ? Hikari.Theme.HoverChrome : Brushes.Transparent;
        BorderBrush = picked ? Hikari.Theme.SelectionRing : Brushes.Transparent;
        AutomationProperties.SetName(this, label.Text);
    }
}
