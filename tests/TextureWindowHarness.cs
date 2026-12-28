using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using HikariHopper.Tests.Textures;
using HikariHopper.ViewModels;
using HikariHopper.Views;

namespace HikariHopper.Tests;

/// <summary>
/// Builds a headless <see cref="TextureEditor"/> over a real view model, as a tab's page: filling a host window, here one
/// sized so the editor is exactly 1250×738. Points given to the input helpers are in the editor's own coordinates.
/// </summary>
internal sealed class TextureWindowHarness
{
    /// <summary>The editor's size inside the host window.</summary>
    public const double EditorWidth = 1250, EditorHeight = 738;

    public TextureWindowHarness(FakeClipboard? clipboard = null)
    {
        Clipboard = clipboard ?? new FakeClipboard();
        ViewModel = TextureTestKit.Viewer(Clipboard);
        Window = new TextureEditor(Tab, ViewModel);
        Host = new Window { Width = EditorWidth, Height = EditorHeight, Content = Window };
        Host.Show();
    }

    public FakeClipboard Clipboard { get; }

    public TextureViewerViewModel ViewModel { get; }

    /// <summary>The tab the editor is the page of.</summary>
    public ExplorerViewModel Tab { get; } = new() { IsFileTab = true };

    /// <summary>The window the editor is in.</summary>
    public Window Host { get; }

    /// <summary>The editor (named for the window it used to be).</summary>
    public TextureEditor Window { get; }

    public TextureViewport Viewport => Window.Preview.Viewport;

    /// <summary>Opens a document and waits for its previews and thumbnails.</summary>
    public TextureWindowHarness Open(string name, byte[] data, string path = "")
    {
        ViewModel.OpenDictionary(name, path, data);
        Settle();
        TestWait.Settle();
        return this;
    }

    /// <summary>Waits for the operation running in the background (a resize, a format change) to finish and show.</summary>
    public void WaitIdle()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (ViewModel.OperationBusy)
        {
            Assert.True(clock.ElapsedMilliseconds < 10_000, "Waited 10 s for the editor's operation to finish");
            Settle();
        }
        Settle();
    }

    public void Settle()
    {
        TextureTestKit.Settle(ViewModel);
        Pump();
    }

    public static void Pump()
    {
        for (int i = 0; i < 4; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    /// <summary>A point in the editor, in the host window's coordinates.</summary>
    public Point ToHost(Point point) =>
        Window.TranslatePoint(point, Host) ?? point;

    public void Click(double x, double y, MouseButton button = MouseButton.Left, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        Point at = ToHost(new Point(x, y));
        Host.MouseMove(at, modifiers);
        Host.MouseDown(at, button, modifiers);
        Host.MouseUp(at, button, modifiers);
        Pump();
    }

    public void MouseMove(Point point, RawInputModifiers modifiers = RawInputModifiers.None) => Host.MouseMove(ToHost(point), modifiers);

    public void MouseDown(Point point, MouseButton button, RawInputModifiers modifiers = RawInputModifiers.None) =>
        Host.MouseDown(ToHost(point), button, modifiers);

    public void MouseUp(Point point, MouseButton button, RawInputModifiers modifiers = RawInputModifiers.None) =>
        Host.MouseUp(ToHost(point), button, modifiers);

    public void MouseWheel(Point point, Vector delta) => Host.MouseWheel(ToHost(point), delta);

    public void Key(Key key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        Host.KeyPress(key, modifiers, PhysicalKey.None, null);
        Host.KeyRelease(key, modifiers, PhysicalKey.None, null);
        Pump();
    }

    public void DragEnter(double x, double y, params string[] paths) => DragEnter(x, y, [.. paths.Select(File)]);

    public void DragEnter(double x, double y, params IStorageItem[] items)
    {
        Host.DragDrop(ToHost(new Point(x, y)), RawDragEventType.DragEnter, Data(items), DragDropEffects.Copy, RawInputModifiers.None);
        Pump();
    }

    public void Drop(double x, double y, params string[] paths) => Drop(x, y, [.. paths.Select(File)]);

    public void Drop(double x, double y, params IStorageItem[] items)
    {
        DataTransfer data = Data(items);
        Point at = ToHost(new Point(x, y));
        Host.DragDrop(at, RawDragEventType.DragEnter, data, DragDropEffects.Copy, RawInputModifiers.None);
        Host.DragDrop(at, RawDragEventType.Drop, data, DragDropEffects.Copy, RawInputModifiers.None);
        Pump();
    }

    private static DataTransfer Data(IStorageItem[] items)
    {
        var data = new DataTransfer();
        foreach (IStorageItem item in items)
            data.Add(DataTransferItem.CreateFile(item));
        return data;
    }

    private IStorageItem File(string path) =>
        Host.StorageProvider.TryGetFileFromPathAsync(new Uri(path)).GetAwaiter().GetResult()
        ?? throw new InvalidOperationException("The headless storage provider cannot open " + path);
}
