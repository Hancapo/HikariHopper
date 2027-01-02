using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Hikari;
using HikariHopper.Views;
using static HikariHopper.Gallery.Specimen;
using T = Hikari.Theme;

namespace HikariHopper.Gallery.Pages;

internal static class FeedbackPage
{
    public static IReadOnlyList<Specimen> Build() =>
    [
        new([typeof(ThinProgress)], "How far along something is, in a line.",
            Row("Value", "From 0 to 1", [.. ((double[])[0, .35, 1]).Select(value => new ThinProgress { Value = value, Width = 110, VerticalAlignment = VerticalAlignment.Center })])),
        new([typeof(KeyCap)], "A key, by its name or its mark.",
            Row("Text", "", new KeyCap { Text = "Ctrl" }, new KeyCap { Text = "Shift" }, new KeyCap { Text = "S" }),
            Row("IconName", "", [.. ((string[])["arrow-left", "arrow-up", "arrow-right"]).Select(icon => new KeyCap { IconName = icon })])),
        new([typeof(ThemedToolTip), typeof(WindowToolTip)], "What a control does, where its name doesn't say. ThemedToolTip makes it; WindowToolTip shows every one in a window of its own, over the 3D views too.",
            Row("Set", "Shown after resting on it", Tipped())),
        new([typeof(QuestionSheet), typeof(QuestionBody)], "Asks something: an icon, the question, and a line on what comes of it where that isn't plain. The button that acts is last.",
            Row("Words.Detail", "What can't be undone is red", Opener("Open question", Question)),
            Row("Words.About", "What it's about, when that is several things", Opener("Open list", Listed))),
        new([typeof(DialogSheet)], "A few fields and their buttons, as tall as they are. A field has no label: what's in it, its placeholder or its icon says what it is.",
            Row("Body and Buttons", "What's wrong goes under its field", Opener("Open dialog", Fields))),
        new([typeof(ModalSheet), typeof(ModalOverlay)], "A card over the window, blurred and dimmed behind it, for what is read or looked through. Escape, the close mark and Close dismiss it; one can open over another.",
            Row("FooterText", "Sized with the window", Opener("Open sheet", Sheet))),
        new([typeof(SheetFrame)], "What every sheet is drawn in: a heading with a close mark, and a footer. On its own only where a sheet can't be used.",
            Wide(Frame())),
        new([typeof(LoadingOverlay)], "What covers a view while it loads.",
            Wide(Loading())),
        new([typeof(LoadingTrain)], "Its train alone. With motion reduced it stands still.",
            Row("IsRunning", "", Train())),
    ];

    private static ChromeToolButton Tipped()
    {
        var button = new ChromeToolButton { IconKind = "refresh", Bordered = false, Width = 28 };
        ThemedToolTip.Set(button, "Reads the folder again");
        return button;
    }

    private static ChromeToolButton Opener(string text, Func<ModalSheet> sheet)
    {
        var button = new ChromeToolButton { Text = text, Raised = true, Width = 104 };
        button.Click += (_, _) =>
        {
            ModalSheet opened = sheet();
            opened.Closed += (_, _) => Events.Say("ModalSheet.Closed");
            opened.Present(button);
        };
        return button;
    }

    private static ModalSheet Sheet() => new()
    {
        Heading = "SHEET", FooterText = "Saved automatically", MaxSize = new Size(560, 420),
        Content = new StackPanel { Spacing = 12, Children = { InspectorParts.Text("The window behind is a blurred picture of itself, which the title bar isn't part of."), Opener("Open another", Question) } },
    };

    private static QuestionSheet Question()
    {
        var sheet = new QuestionSheet { Heading = "DELETE", Words = { Icon = "trash-2", Ink = T.Error, Question = "Delete “prop_bench_01a.ydr”?", Detail = "It is removed from the archive, not moved to the Recycle Bin." } };
        return Answered(sheet, new ChromeToolButton { Text = "Cancel", Raised = true }, new ChromeToolButton { Text = "Delete", Destructive = true });
    }

    private static QuestionSheet Listed()
    {
        var rows = new StackPanel();
        rows.Children.AddRange(((string[])["adder.ytd", "zentorno.yft", "prop_bench_01a.ydr"]).Select(name => new Border { Height = 26, Padding = new Thickness(8, 0), Child = InspectorParts.Line(T.UiFont, T.FontSize, T.Text, text: name) }));
        var sheet = new QuestionSheet { Heading = "UNSAVED CHANGES", Words = { Icon = "file-stack", Ink = T.InkAsset, Question = "Save 3 files before the tab closes?", About = QuestionBody.Well(rows) } };
        return Answered(sheet, new ChromeToolButton { Text = "Cancel", Raised = true }, new ChromeToolButton { Text = "Don't save", Raised = true }, new ChromeToolButton { Text = "Save all", Primary = true });
    }

    private static DialogSheet Fields()
    {
        var name = new FlatTextField { Height = 28, Text = "New folder" };
        AutomationProperties.SetName(name, "Folder name");
        TextBlock wrong = InspectorParts.Text("A name is needed.");
        (wrong.Foreground, wrong.IsVisible) = (T.Error, false);
        name.TextChanged += (_, _) => wrong.IsVisible = name.Invalid = string.IsNullOrWhiteSpace(name.Text);
        var sheet = new DialogSheet { Heading = "NEW FOLDER", Body = new StackPanel { Spacing = 8, Children = { name, wrong } } };
        return Answered(sheet, new ChromeToolButton { Text = "Cancel", Raised = true }, new ChromeToolButton { Text = "Create", Primary = true });
    }

    private static TSheet Answered<TSheet>(TSheet sheet, params ChromeToolButton[] buttons) where TSheet : DialogSheet
    {
        foreach (ChromeToolButton button in buttons)
        {
            button.Click += (_, _) => sheet.Close();
            sheet.Buttons.Add(button);
        }
        return sheet;
    }

    private static SheetFrame Frame()
    {
        var frame = new SheetFrame
        {
            Heading = "UNSAVED CHANGES", CloseLabel = "Cancel", Width = T.DialogWidth, HorizontalAlignment = HorizontalAlignment.Left,
            Content = new Border { Padding = new Thickness(16), Child = new QuestionBody { Icon = "file", Ink = T.InkAsset, Question = "Save changes to “adder.ytd”?" } },
            Footer = new ChromeToolButton { Text = "Save", Primary = true, Width = DialogSheet.ButtonWidth, Height = Hikari.Theme.DialogButtonHeight, HorizontalAlignment = HorizontalAlignment.Right },
        };
        frame.CloseRequested += () => Events.Say("SheetFrame.CloseRequested");
        return frame;
    }

    private static Border Loading()
    {
        var overlay = new LoadingOverlay { Title = "LOADING GAME", Detail = "update/update.rpf", Progress = .42, ProgressText = "42%", CanCancel = true, IsRunning = true };
        overlay.CancelRequested += (_, _) => Events.Say("LoadingOverlay.CancelRequested");
        return new Border { Height = 290, CornerRadius = T.PanelCorner, ClipToBounds = true, Background = T.AppBg, Child = overlay };
    }

    private static StackPanel Train()
    {
        var train = new LoadingTrain { IsRunning = true };
        var moves = new OnOffSwitch { IsOn = true, VerticalAlignment = VerticalAlignment.Center };
        moves.Toggled += (_, _) => train.IsRunning = moves.IsOn;
        return Line(train, moves);
    }
}
