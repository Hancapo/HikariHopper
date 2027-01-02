using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Hikari;
using HikariHopper.Core;

namespace HikariHopper.Views;

/// <summary>Files as the sheets that ask about several list them.</summary>
internal static class FileRows
{
    public const double Height = 34;

    /// <summary>The most in sight: past them the list scrolls, so a sheet never outgrows the window.</summary>
    public const int Most = 8;

    /// <summary>A file's row: its icon in its kind's ink, as the explorer lists it, its name, and where it is.</summary>
    /// <param name="seam">Whether it's under another.</param>
    public static Border Row(string name, string where, bool seam, bool folder = false)
    {
        var icon = new LucideIcon { IconName = folder ? "folder" : "file", Width = 16, Height = 16, Stroke = folder ? Hikari.Theme.TextDim : InkFor(name), VerticalAlignment = VerticalAlignment.Center };
        TextBlock label = InspectorParts.Line(Hikari.Theme.UiFont, Hikari.Theme.FontSize, Hikari.Theme.Text, text: name);
        TextBlock place = InspectorParts.Line(Hikari.Theme.MonoFont, Hikari.Theme.SmallFontSize, Hikari.Theme.TextFaint, text: where);
        place.Margin = new Thickness(12, 0, 0, 0);
        Grid.SetColumn(label, 2);
        Grid.SetColumn(place, 3);
        return new Border
        {
            Height = Height,
            BorderBrush = Hikari.Theme.BorderHard,
            BorderThickness = new Thickness(0, seam ? 1 : 0, 0, 0),
            Child = new Grid { ColumnDefinitions = new ColumnDefinitions("16,10,*,Auto"), Margin = new Thickness(8, 0, 12, 0), Children = { icon, label, place } },
        };
    }

    /// <summary>The ink the explorer gives a file of this name: data for text and metadata, asset for models and textures.</summary>
    internal static IBrush InkFor(string name) =>
        FileGlyph.TintFor(FileGlyph.Resolve("file", RpfProvider.FileKind(name)).Family, selected: false);
}
