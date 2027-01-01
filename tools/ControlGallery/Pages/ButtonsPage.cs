using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using HikariHopper.Views;
using HikariHopper.Views.Controls;
using static HikariHopper.Gallery.Specimen;
using T = HikariHopper.Ui.Theme;

namespace HikariHopper.Gallery.Pages;

internal static class ButtonsPage
{
    public static IReadOnlyList<Specimen> Build() =>
    [
        new([typeof(ChromeToolButton)], "The button, in every form: with a name, an icon or both, and raised, sunken or bare as its place asks.",
            Row("Raised", "A dialog's plain button", Button(new() { Text = "Cancel", Raised = true, Width = 88 }), Off(new() { Text = "Cancel", Raised = true, Width = 88 })),
            Row("Primary", "What a dialog is for", Button(new() { Text = "Save", Primary = true, Width = 88 }), Off(new() { Text = "Save", Primary = true, Width = 88 })),
            Row("Destructive", "What can't be undone", Button(new() { Text = "Delete", Destructive = true, Width = 88 }), Off(new() { Text = "Delete", Destructive = true, Width = 88 })),
            Row("Bordered", "An outline and no fill", Button(new() { Text = "Browse…", Width = 88 }), Off(new() { Text = "Browse…", Width = 88 })),
            Row("Icon", "Without a border, for toolbars and headers", Icon("refresh"), Icon("copy"), Icon("funnel"), Icon("settings"), Off(new() { IconKind = "close", Bordered = false, Width = 28 })),
            Row("Sunken", "On, for a button that stays down", Toggle(new() { IconKind = "panel", Bordered = false, Width = 30, Sunken = true }), Toggle(new() { IconKind = "bookmark", Bordered = false, Width = 30 })),
            Row("InWell", "Segments of a sunken group: the one chosen is raised", Well()),
            Row("Segment", "Joined over a 3D view: those on take the accent", Segments())),
        new([typeof(MenuBarButton)], "A menu's title. While its menu is open it joins it, its outline open at the foot.",
            Row("At rest and open", "", Title("File", false), Title("Edit", true))),
        new([typeof(WindowControlButton), typeof(WindowControlGlyph)], "The window's own buttons, drawn on whole pixels.",
            Row("Separated", "With a seam at its left, in compact bars", Controls(true)),
            Row("Without seams", "As in the main window", Controls(false)),
            Row("WindowControlGlyph", "The mark alone", [.. Kinds.Select(kind => new WindowControlGlyph { Kind = kind, Ink = T.TextRow })])),
        new([typeof(WindowTitleBar)], "The app's title bar over the native frame, which Windows still moves, snaps and maximizes. It is the one at the top of this window.",
            Row("ShowTitle", "", Switch(true, (bar, on) => bar.ShowTitle = on)),
            Row("Seams", "Hard lines between the buttons and along its edges", Switch(false, (bar, on) => bar.Seams = on)),
            Row("LeadingContent", "What sits after the emblem: the app's menus", Switch(false, (bar, on) => bar.LeadingContent = on ? MenusPage.Menus() : null))),
    ];

    private static readonly string[] Kinds = ["minimize", "maximize", "restore", "close"];

    private static ChromeToolButton Button(ChromeToolButton button)
    {
        string name = button.Text.Length > 0 ? button.Text : button.IconKind;
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => Events.Say($"ChromeToolButton.Click  {name}");
        return button;
    }

    private static ChromeToolButton Off(ChromeToolButton button)
    {
        button.IsEnabled = false;
        return Button(button);
    }

    private static ChromeToolButton Icon(string kind) => Button(new() { IconKind = kind, Bordered = false, Width = 28 });

    private static ChromeToolButton Toggle(ChromeToolButton button)
    {
        button.Click += (_, _) => button.Sunken = !button.Sunken;
        return Button(button);
    }

    private static Border Well()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        foreach (string kind in (string[])["list", "grid"])
        {
            ChromeToolButton button = Button(new() { IconKind = kind, Bordered = false, InWell = true, Sunken = kind == "list", Width = 30, Height = 26, CornerRadius = T.InnerCorner });
            button.Click += (_, _) =>
            {
                foreach (ChromeToolButton each in row.Children.OfType<ChromeToolButton>())
                    each.Sunken = each == button;
            };
            row.Children.Add(button);
        }
        return new Border { Background = T.InsetBg, CornerRadius = T.ControlCorner, Padding = new Thickness(2), Child = row };
    }

    private static RoundedClip Segments()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 1, Background = T.BorderHard };
        foreach (string kind in (string[])["sun", "shadows", "skeleton", "stats"])
            row.Children.Add(Toggle(new() { IconKind = kind, Bordered = false, Segment = true, Sunken = kind == "sun", Width = 32, CornerRadius = default, IsEnabled = kind != "stats" }));
        return new RoundedClip { Radius = T.ControlRadius, Child = row };
    }

    private static MenuBarButton Title(string text, bool open) => new() { Text = text, MenuOpen = open, Padding = new Thickness(10, 0), FontSize = 13, Height = T.MenuHeight };

    private static StackPanel Controls(bool separated)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (string kind in Kinds)
        {
            var button = new WindowControlButton { Kind = kind, Separated = separated };
            AutomationProperties.SetName(button, kind);
            button.Click += (_, _) => Events.Say($"WindowControlButton.Click  {kind}");
            row.Children.Add(button);
        }
        return row;
    }

    // Turns something of the window's own bar on and off.
    private static OnOffSwitch Switch(bool on, Action<WindowTitleBar, bool> turn)
    {
        var choice = new OnOffSwitch { IsOn = on };
        choice.Toggled += (_, _) =>
        {
            if (TopLevel.GetTopLevel(choice) is GalleryWindow window)
                turn(window.TitleBar, choice.IsOn);
        };
        return choice;
    }
}
