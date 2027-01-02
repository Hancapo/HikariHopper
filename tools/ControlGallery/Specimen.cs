using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Hikari;
using HikariHopper.Views;
using T = Hikari.Theme;

namespace HikariHopper.Gallery;

/// <summary>One control of the gallery's: its name, what it's for, and its forms, each on a row of a card.</summary>
internal sealed class Specimen : StackPanel
{
    /// <param name="shows">The classes it shows: the one it's named after, then those that only go with it.</param>
    public Specimen(Type[] shows, string said, params Control[] rows) : this(shows[0].Name, said, rows)
    {
        Shows = shows;
        if (shows.Length > 1)
            Heading.Children.Add(InspectorParts.Line(T.MonoFont, T.SmallFontSize, T.TextFaint, text: string.Join("  ", shows.Skip(1).Select(type => type.Name))));
    }

    public Specimen(string name, string said, params Control[] rows)
    {
        (Title, Said, Forms) = (name, said, [.. rows.OfType<SettingsRow>()]);
        Spacing = 6;
        Margin = new Thickness(0, 0, 0, 22);
        Heading.Children.Add(InspectorParts.Line(T.MonoFont, 14, T.Text, Avalonia.Media.FontWeight.Bold, name));
        Children.Add(Heading);
        TextBlock about = InspectorParts.Text(said);
        about.Margin = new Thickness(0, 0, 0, 4);
        Children.Add(about);
        var card = new SettingsCard();
        card.Rows.AddRange(rows);
        Children.Add(card);
    }

    public string Title { get; }

    /// <summary>What it's for.</summary>
    public string Said { get; }

    /// <summary>Its forms, those with a name.</summary>
    public IReadOnlyList<SettingsRow> Forms { get; }

    public IReadOnlyList<Type> Shows { get; } = [];

    private WrapPanel Heading { get; } = new() { ItemSpacing = 12, LineSpacing = 2 };

    /// <summary>Whether it's one of those searched for: by its name, or a class' that goes with it.</summary>
    public bool Matches(string typed) =>
        Title.Contains(typed, StringComparison.OrdinalIgnoreCase) || Shows.Any(type => type.Name.Contains(typed, StringComparison.OrdinalIgnoreCase));

    /// <summary>One of its forms: what sets it apart, and the control.</summary>
    public static SettingsRow Row(string title, string detail, params Control[] controls) => new()
    {
        Title = title, Detail = detail, Actions = controls is [var one] ? one : Line(controls),
    };

    /// <summary>A form as wide as the card.</summary>
    public static Border Wide(Control control) => new() { Padding = new Thickness(14, 12), Child = control };

    public static StackPanel Line(params Control[] controls)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        line.Children.AddRange(controls);
        return line;
    }
}

/// <summary>A page of the gallery's: controls that go together.</summary>
internal sealed record GalleryPage(string Name, string Icon, Func<IReadOnlyList<Specimen>> Build)
{
    public static IReadOnlyList<GalleryPage> All { get; } =
    [
        new("Theme", "palette", Pages.ThemePage.Build),
        new("Buttons", "square-dashed-mouse-pointer", Pages.ButtonsPage.Build),
        new("Choices", "check", Pages.ChoicesPage.Build),
        new("Text and numbers", "type", Pages.FieldsPage.Build),
        new("Menus", "list", Pages.MenusPage.Build),
        new("Feedback", "info", Pages.FeedbackPage.Build),
        new("Layout", "layout-template", Pages.LayoutPage.Build),
        new("Icons", "image", Pages.IconsPage.Build),
    ];
}

/// <summary>What the controls say as they're used, for the line at the window's foot.</summary>
internal static class Events
{
    public static event Action<string>? Said;

    public static void Say(string text) => Said?.Invoke(text);
}
