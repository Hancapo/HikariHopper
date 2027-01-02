using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Hikari;
using HikariHopper.Views;
using static HikariHopper.Gallery.Specimen;
using T = Hikari.Theme;

namespace HikariHopper.Gallery.Pages;

/// <summary>What every control is drawn with: the theme's colours, letters and corners, read from it, so none is left out.</summary>
internal static class ThemePage
{
    public static IReadOnlyList<Specimen> Build() =>
    [
        new("Colours", "The brushes of Hikari.Theme, by name. Chrome and lists are steps of one blue-grey; the green marks a selection, the blue what is on.", Wide(Colours())),
        new("Letters", "Archivo for the interface, Space Mono for names, numbers and paths.",
            Row("UiFont", "FontSize, 12", InspectorParts.Line(T.UiFont, T.FontSize, T.Text, text: "The quick brown fox 0123456789")),
            Row("UiFont, small", "SmallFontSize, 10", InspectorParts.Line(T.UiFont, T.SmallFontSize, T.TextDim, text: "The quick brown fox 0123456789")),
            Row("MonoFont", "FontSize, 12", InspectorParts.Line(T.MonoFont, T.FontSize, T.Text, text: "prop_bench_01a.ydr")),
            Row("MonoFont, small", "SmallFontSize, 10", InspectorParts.Line(T.MonoFont, T.SmallFontSize, T.TextDim, text: "0x1A2B3C4D  128.50")),
            Row("Badges", "BadgeFontSize, 9", InspectorParts.Line(T.MonoFont, T.BadgeFontSize, T.Text, FontWeight.Bold, "G  12")),
            Row("Notes", "NoteFontSize, 11", InspectorParts.Line(T.MonoFont, T.NoteFontSize, T.TextDim, text: "Status bars, key hints, what goes with a larger line")),
            Row("Titles", "TitleFontSize, 13", InspectorParts.Line(T.UiFont, T.TitleFontSize, T.Text, text: "The menus' titles, the name of a game or a path")),
            Row("Headings", "HeadingFontSize, 14", InspectorParts.Line(T.UiFont, T.HeadingFontSize, T.Text, FontWeight.SemiBold, "What a whole sheet is about"))),
        new("Corners", "The radii, each for its own kind of thing.", Wide(Corners())),
    ];

    private static WrapPanel Colours()
    {
        var panel = new WrapPanel { ItemSpacing = 10, LineSpacing = 12 };
        foreach (PropertyInfo property in typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Static))
        {
            if (property.GetValue(null) is not IImmutableSolidColorBrush brush)
                continue;
            panel.Children.Add(new StackPanel
            {
                Width = 130, Spacing = 3,
                Children =
                {
                    new Border { Height = 34, CornerRadius = T.ControlCorner, Background = brush, BorderBrush = T.Border, BorderThickness = new Thickness(1) },
                    InspectorParts.Line(T.UiFont, 11, T.TextRow, text: property.Name),
                    InspectorParts.Line(T.MonoFont, 9, T.TextFaint, text: Said(brush.Color)),
                },
            });
        }
        return panel;
    }

    private static string Said(Color colour) =>
        $"#{colour.R:X2}{colour.G:X2}{colour.B:X2}" + (colour.A == 255 ? "" : $" {Math.Round(colour.A / 2.55)}%");

    private static WrapPanel Corners()
    {
        var panel = new WrapPanel { ItemSpacing = 10, LineSpacing = 12 };
        foreach (FieldInfo field in typeof(T).GetFields(BindingFlags.Public | BindingFlags.Static).Where(field => field.IsLiteral && field.Name.EndsWith("Radius")))
        {
            double radius = (double)field.GetRawConstantValue()!;
            panel.Children.Add(new StackPanel
            {
                Width = 130, Spacing = 3,
                Children =
                {
                    new Border { Height = 34, CornerRadius = new CornerRadius(radius), Background = T.ChromeRaised, BorderBrush = T.Border, BorderThickness = new Thickness(1) },
                    InspectorParts.Line(T.UiFont, 11, T.TextRow, text: field.Name),
                    InspectorParts.Line(T.MonoFont, 9, T.TextFaint, text: $"{radius} px"),
                },
            });
        }
        return panel;
    }
}
