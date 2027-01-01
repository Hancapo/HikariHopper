using Avalonia;
using Avalonia.Layout;
using HikariHopper.Core;
using HikariHopper.Views.Controls;

namespace HikariHopper.Views;

/// <summary>What the Inspector's sheets for the maps have of their own, beside <see cref="InspectorParts"/>.</summary>
internal static class MapParts
{
    /// <summary>A flag's check box, by the game's own name for it or by what it does.</summary>
    internal static SquareCheckBox CheckOf(MapFlag flag, bool exact)
    {
        var box = new SquareCheckBox { Text = exact ? flag.Exact : flag.Name, Height = 26, Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch };
        if (exact)
            (box.FontFamily, box.FontSize) = (Ui.Theme.MonoFont, Ui.Theme.SmallFontSize);
        if (flag.Tip.Length > 0)
            ThemedToolTip.Set(box, flag.Tip);
        return box;
    }

    // Names as the game's files have them; one that isn't known, by its hash.
    internal static string? NameWrong(string name) =>
        name.All(letter => char.IsAsciiLetterOrDigit(letter) || letter is '_' or '-' or '@' or '+' or '.' or '!') ? null : "It can’t have this name";
}
