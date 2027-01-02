using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Hikari;
using HikariHopper.Views;
using static HikariHopper.Gallery.Specimen;
using T = Hikari.Theme;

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
            Row("Sunken", "On, for a button that stays down", Toggle(new() { IconKind = "panel", Bordered = false, Width = 30, Sunken = true }), Toggle(new() { IconKind = "bookmark", Bordered = false, Width = 30 }))),
        new([typeof(ToolWell)], "A group of a toolbar's buttons, sunken: one that's on is raised in it. Groups are 8 px apart. To choose one of two or three, SegmentedSwitch.",
            Row("Tools", "An icon is enough, with its name on its tooltip", Well(24)),
            Row("ToolHeight", "26 in a tab's own toolbar, 18 or 20 in a status bar", Well(26), Well(18))),
        new([typeof(ToolStrip)], "A group of tools over a 3D view, joined: those on take the accent. Groups are 6 px apart.",
            Row("Tools", "", Strip(Orientation.Horizontal)),
            Row("Orientation", "Down a side of the view", Strip(Orientation.Vertical))),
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

    private static ToolWell Well(double height)
    {
        var well = new ToolWell { ToolHeight = height };
        foreach (string kind in (string[])["minus", "plus", "checkerboard"])
            well.Tools.Add(Toggle(new() { IconKind = kind, Sunken = kind == "checkerboard" }));
        return well;
    }

    private static ToolStrip Strip(Orientation orientation)
    {
        var strip = new ToolStrip { Orientation = orientation };
        foreach ((string icon, string says) in ((string, string)[])[("shadows", "Shadows"), ("skeleton", "Skeleton"), ("lights", "Lights")])
            strip.Tools.Add(Toggle(ToolStrip.Tool(icon, says, () => { })));
        (strip.Tools[0] as ChromeToolButton)?.Sunken = true;
        strip.Tools[2].IsEnabled = false;
        return strip;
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
