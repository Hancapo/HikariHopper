using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Hikari;
using HikariHopper.Gallery;

namespace HikariHopper.Tests;

/// <summary>The control gallery (tools/ControlGallery) shows every control of the app's own.</summary>
public sealed class ControlGalleryTests
{
    [AvaloniaFact]
    public void EveryControlIsInTheGallery()
    {
        HashSet<Type> shown = [.. GalleryPage.All.SelectMany(page => page.Build()).SelectMany(specimen => specimen.Shows)];
        string[] missing = [.. typeof(ChromeToolButton).Assembly.GetTypes().Where(type => type.IsSubclassOf(typeof(Control)) && !type.IsNested && !shown.Contains(type)).Select(type => type.Name).Order()];
        Assert.Equal([], missing);
    }

    [AvaloniaFact]
    public void EachPageIsDrawnAndAControlIsFoundByName()
    {
        var window = new GalleryWindow();
        window.Show();
        string? pictures = Environment.GetEnvironmentVariable("HIKARI_TEST_PICTURES");
        foreach (GalleryPage page in GalleryPage.All)
        {
            window.Page = page;
            Pump();
            Assert.NotEmpty(window.Shown);
            Assert.All(window.Shown, specimen => Assert.True(specimen.Bounds.Height > 0, $"{page.Name}: {specimen.Title}"));
            if (pictures is null)
                continue;
            // The whole page, however long.
            window.Height = Math.Max(800, window.Shown.Sum(specimen => specimen.Bounds.Height + 22) + 120);
            Pump();
            window.CaptureRenderedFrame()!.Save(Path.Combine(pictures, $"gallery-{page.Name}.png"));
            window.Height = 800;
        }

        window.Search.Text = "switchside";
        Pump();
        Assert.Equal(["SegmentedSwitch"], window.Shown.Select(specimen => specimen.Title));
        window.Search.Text = "nothing like it";
        Pump();
        Assert.Empty(window.Shown);
        window.Page = GalleryPage.All[1];
        Assert.Contains(window.Shown, specimen => specimen.Title == nameof(ChromeToolButton));
        window.Close();
    }

    [AvaloniaFact]
    public void ItsListSaysWhatEachControlIsForAndWhereItsUsed()
    {
        string all = ControlIndex.Of(""), one = ControlIndex.Of("toolwell");
        Assert.All(GalleryPage.All.SelectMany(page => page.Build()).SelectMany(specimen => specimen.Shows), type => Assert.Contains(type.Name, all));
        Assert.StartsWith("# Buttons", one);
        Assert.Contains("ToolHeight: ", one);
        Assert.Contains("src/Views/StatusBar.axaml:", one);
        Assert.DoesNotContain("QuestionSheet", one);
        Assert.StartsWith("No control", ControlIndex.Of("nothing like it"));
    }

    [AvaloniaFact]
    public void WhatItsButtonsOpenOpens()
    {
        var window = new GalleryWindow { Page = GalleryPage.All.Single(page => page.Name == "Menus") };
        window.Show();
        Pump();
        Click("Open menu");
        Assert.True(RetroMenu.AnyOpenOver(window));
        Picture("menu");
        RetroMenu.CloseLastOpen(window);
        Click("Open panel");
        Assert.Single(window.OwnedWindows.OfType<DropdownWindow>()).Close();

        window.Page = GalleryPage.All.Single(page => page.Name == "Feedback");
        Pump();
        Click("Open sheet");
        Assert.True(Hikari.ModalOverlay.IsOpen(window));
        // One over the other.
        Click("Open another");
        for (int i = 0; i < 30; i++)
            Pump();
        Picture("sheet");
        window.Close();

        void Click(string text)
        {
            window.GetVisualDescendants().OfType<ChromeToolButton>().Single(button => button.Text == text).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
        }

        void Picture(string name)
        {
            if (Environment.GetEnvironmentVariable("HIKARI_TEST_PICTURES") is { } pictures)
                window.CaptureRenderedFrame()!.Save(Path.Combine(pictures, $"gallery-{name}.png"));
        }
    }

    private static void Pump()
    {
        for (int i = 0; i < 3; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }
}
