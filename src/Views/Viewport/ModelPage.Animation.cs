using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using HikariHopper.Core;
using HikariHopper.Rendering;
using HikariHopper.Rendering.Animation;
using HikariHopper.Rendering.World;
using HikariHopper.ViewModels;
using HikariHopper.Views.Controls;

namespace HikariHopper.Views;

// A dictionary of animation clips in the page: the objects it animates beside the view, which plays the one picked.
public partial class ModelPage
{
    private AnimationPanel? animations;
    private AnimationFile? animated;
    private ObjectPictures? pictures;
    // Counts the objects picked: one read after another was picked isn't shown.
    private int picks;
    private bool destroyed;

    /// <summary>The objects a dictionary of clips animates; none on a model's page.</summary>
    internal AnimationPanel? Animations => animations;

    /// <summary>Done once what the dictionary animates is listed.</summary>
    internal Task AnimationsRead { get; private set; } = Task.CompletedTask;

    /// <summary>Done once the object picked last is read, and its viewer made.</summary>
    internal Task ObjectShown { get; private set; } = Task.CompletedTask;

    /// <summary>Shows a dictionary of animation clips in place of what was shown before.</summary>
    internal void ShowAnimations(AnimationFile file)
    {
        if (animations is null)
        {
            animations = new AnimationPanel();
            animations.ObjectPicked += item => ObjectShown = Play(item);
            animations.OpenRequested += item => tab.OpenAnimated(item);
        }
        animated = file;
        picks++;
        pictures?.Dispose();
        pictures = null;
        animations.Show(null);
        ShowNote("");
        Show(new ModelFile("", []), animations);
        Viewer!.Say($"Reading {file.Name}…");
        AnimationsRead = List(file);
    }

    private async Task List(AnimationFile file)
    {
        AnimationContents contents;
        try
        {
            contents = await file.Contents;
        }
        catch (Exception error) when (OperationErrors.IsExpected(error))
        {
            if (animated == file && !destroyed)
            {
                Viewer?.Say($"Couldn't read {file.Name}: {error.Message}");
                ShowNote("It can't be read");
            }
            return;
        }
        if (animated != file || destroyed)
            return;
        Viewer?.Say("");
        animations!.Show(contents);
        if (contents.Objects.Count == 0)
        {
            ShowNote("It doesn't animate objects");
            return;
        }
        pictures = new ObjectPictures(new Models(file, contents.Objects));
        ObjectPictures taking = pictures;
        taking.Made += (key, picture) =>
        {
            if (picture is not null)
                Dispatcher.UIThread.Post(() =>
                {
                    if (pictures == taking)
                        animations.ShowPicture((int)key.Hash, BitmapOf(picture));
                });
        };
        taking.Want(Enumerable.Range(0, contents.Objects.Count).Select(Models.KeyOf));
        animations.Pick(animations.Lines[0]);
    }

    private async Task Play(AnimatedObject item)
    {
        if (animated is not { } file)
            return;
        int pick = ++picks;
        ModelFile model;
        try
        {
            model = await Task.Run(() => file.Open(item));
        }
        catch (Exception error) when (OperationErrors.IsExpected(error))
        {
            if (pick == picks && !destroyed)
                Viewer?.Say($"Couldn't read {item.File}: {error.Message}");
            return;
        }
        if (pick == picks && !destroyed)
            Show(model, animations);
    }

    private static unsafe Bitmap BitmapOf(ObjectPicture picture)
    {
        fixed (byte* pixels = picture.Pixels)
            return new Bitmap(Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Opaque, (nint)pixels,
                new PixelSize(ObjectPictures.Size, ObjectPictures.Size), new Vector(96, 96), ObjectPictures.Size * 4);
    }

    // What's said in the view's place, which is a window of its own that nothing here can be drawn over; "" for the view.
    private void ShowNote(string text)
    {
        noted = text.Length > 0;
        NoteText.Text = text;
        NoteHost.IsVisible = noted;
        RefreshView(settled: true);
    }

    private bool noted;

    // The objects' models for their pictures, each by its place in the dictionary's.
    private sealed class Models(AnimationFile file, IReadOnlyList<AnimatedObject> objects) : IPictureModels
    {
        public static WorldAssetKey KeyOf(int index) => new((uint)index, 0);

        public bool Hold() => true;

        public void Release()
        {
        }

        public string Root => "";

        public string Fingerprint => "";

        public bool Passing(WorldAssetKey key) => true;

        public DrawableScene LoadScene(WorldAssetKey key)
        {
            ModelFile model = file.Open(objects[(int)key.Hash]);
            var (content, failure) = ModelViewer.Read(model, model.Data, model.GameDictionaries?.GetAwaiter().GetResult() ?? [], null);
            return content?.Surfaces ?? throw new InvalidDataException(failure ?? "Nothing to draw");
        }
    }
}
