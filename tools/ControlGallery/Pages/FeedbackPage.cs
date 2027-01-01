using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using HikariHopper.Views;
using HikariHopper.Views.Controls;
using static HikariHopper.Gallery.Specimen;
using T = HikariHopper.Ui.Theme;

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
        new([typeof(ModalSheet), typeof(ModalOverlay)], "A card over the window, blurred and dimmed behind it. Escape, the close mark and Close dismiss it; one can open over another.",
            Row("FooterText", "Sized with the window", Opener("Open sheet", () => Sheet(false))),
            Row("FitsContent and Footer", "As tall as what it holds, with its own buttons", Opener("Open question", () => Sheet(true)))),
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

    private static ModalSheet Sheet(bool question)
    {
        if (!question)
            return new ModalSheet
            {
                Heading = "SHEET", FooterText = "Saved automatically", MaxSize = new Size(560, 420),
                Content = new StackPanel { Spacing = 12, Children = { InspectorParts.Text("The window behind is a blurred picture of itself, which the title bar isn't part of."), Opener("Open another", () => Sheet(true)) } },
            };
        var sheet = new ModalSheet { Heading = "DELETE FILE", FitsContent = true, MinSize = new Size(380, 120), MaxSize = new Size(380, 300), Content = InspectorParts.Text("prop_bench_01a.ydr will be deleted from the archive.") };
        var cancel = new ChromeToolButton { Text = "Cancel", Raised = true, Width = 88 };
        var delete = new ChromeToolButton { Text = "Delete", Destructive = true, Width = 88 };
        cancel.Click += (_, _) => sheet.Close();
        delete.Click += (_, _) => sheet.Close();
        StackPanel buttons = Line(cancel, delete);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        sheet.Footer = buttons;
        return sheet;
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
