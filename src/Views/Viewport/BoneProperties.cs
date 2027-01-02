using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Hikari;
using HikariHopper.Rendering;

namespace HikariHopper.Views;

/// <summary>
/// A bone's properties, to read: its tag and place in the skeleton, the bone it hangs from (a click goes to it), where it
/// is from it, and about and along which axes it can move, with how far where the file says so.
/// </summary>
internal sealed class BoneProperties : DetailProperties
{
    /// <summary>The colour of a bone's icon: the bones' own on the model.</summary>
    internal static readonly IImmutableSolidColorBrush Ink = new ImmutableSolidColorBrush(Color.FromRgb((byte)BoneShapes.Colour, (byte)(BoneShapes.Colour >> 8), (byte)(BoneShapes.Colour >> 16)));

    private readonly TextBlock tag = Line(Hikari.Theme.TextRow, Hikari.Theme.MonoFont);
    private readonly TextBlock index = Line(Hikari.Theme.TextRow, Hikari.Theme.MonoFont);
    private readonly TextBlock parent = Line(Hikari.Theme.TextRow, Hikari.Theme.UiFont);
    private readonly Grid tagRow;
    private readonly TextBlock[][] placement = [Values(), Values(), Values()];
    private readonly Freedom[] freedoms = [new("°"), new(" m"), new("×")];

    public BoneProperties() : base("Bone", "Click a bone, here or on the model, to see its properties.", "bone", Ink)
    {
        Tool("focus", "Go to it", () => FrameRequested?.Invoke());
        parent.Background = Brushes.Transparent;
        parent.HorizontalAlignment = HorizontalAlignment.Left;
        parent.PointerPressed += (_, e) =>
        {
            if (parent.Cursor is null || !e.GetCurrentPoint(parent).Properties.IsLeftButtonPressed)
                return;
            ParentRequested?.Invoke();
            e.Handled = true;
        };
        Fill(
        [
            tagRow = Row("Tag", tag),
            Row("Index", index),
            Row("Parent", parent),
            Section("PLACEMENT"),
            About(Row("Position", Axes(placement[0]), 30), "Where it is from the bone it hangs from, in metres"),
            About(Row("Rotation", Axes(placement[1]), 30), "How it's turned from the bone it hangs from, in degrees: about X first, then Y, then Z"),
            Row("Scale", Axes(placement[2]), 30),
            Section("CAN MOVE"),
            Row("Rotate", freedoms[0], double.NaN),
            Row("Slide", freedoms[1], double.NaN),
            Row("Scale", freedoms[2], double.NaN),
        ]);
        Show(null, 0);
    }

    /// <summary>Asks for the camera to be turned to it.</summary>
    public event Action? FrameRequested;

    /// <summary>The bone's parent was clicked.</summary>
    public event Action? ParentRequested;

    /// <summary>The bone shown; none while none is picked.</summary>
    internal SceneBone? Bone { get; private set; }

    /// <summary>What the parent says; for tests.</summary>
    internal string ParentText => parent.Text ?? "";

    /// <summary>Position, rotation and scale as shown, X, Y and Z of each; for tests.</summary>
    internal IReadOnlyList<string[]> Placement => [.. placement.Select(line => line.Select(value => value.Text ?? "").ToArray())];

    /// <summary>How it can rotate, slide and scale, as shown: the axes lit, and the limits; for tests.</summary>
    internal IReadOnlyList<string> Moves => [.. freedoms.Select(each => each.Said)];

    /// <summary>Asks for the parent, as a click on it does.</summary>
    internal void GoToParent() => ParentRequested?.Invoke();

    /// <summary>Shows a bone; no skeleton says how to pick one.</summary>
    public void Show(SceneSkeleton? skeleton, int at)
    {
        Bone = skeleton?.Bones[at];
        Present(Bone?.Name);
        if (Bone is not { } bone)
            return;
        tag.Text = bone.Tag.ToString(CultureInfo.InvariantCulture);
        index.Text = bone.Index.ToString(CultureInfo.InvariantCulture);
        int above = skeleton!.Above(at);
        parent.Text = above >= 0 ? skeleton.Bones[above].Name : "None";
        parent.Foreground = above >= 0 ? Ink : Hikari.Theme.TextFaint;
        parent.Cursor = above >= 0 ? new Cursor(StandardCursorType.Hand) : null;
        Put(placement[0], bone.Position, "0.###");
        Put(placement[1], EulerAngles.Of(bone.Rotation), "0.#");
        Put(placement[2], bone.Scale, "0.###");
        freedoms[0].Show(bone.Rotates);
        freedoms[1].Show(bone.Slides);
        freedoms[2].Show(bone.Scales);
    }

    // One way a bone can move: a chip for each axis, lit where it can, and how far. One range goes beside the chips, and
    // several under them, each led by its axis.
    private sealed class Freedom : StackPanel
    {
        private readonly string unit;
        private readonly Border[] chips;
        private readonly TextBlock beside = Line(Hikari.Theme.TextRow, Hikari.Theme.MonoFont, size: Hikari.Theme.SmallFontSize);
        private readonly StackPanel ranges = new() { Spacing = 2 };

        public Freedom(string unit)
        {
            this.unit = unit;
            chips = [.. "XYZ".Select(letter =>
            {
                TextBlock text = Line(Hikari.Theme.TextFaint, Hikari.Theme.MonoFont, size: Hikari.Theme.SmallFontSize);
                text.Text = letter.ToString();
                text.HorizontalAlignment = HorizontalAlignment.Center;
                return new Border { Width = 22, Height = 18, CornerRadius = Hikari.Theme.InnerCorner, Child = text };
            })];
            beside.Margin = new Thickness(5, 0, 0, 0);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, Height = 22 };
            row.Children.AddRange(chips);
            row.Children.Add(beside);
            Children.Add(row);
            Children.Add(ranges);
        }

        public string Said { get; private set; } = "";

        public void Show(BoneFreedom freedom)
        {
            for (int i = 0; i < 3; i++)
            {
                bool lit = Has(i);
                chips[i].Background = lit ? Hikari.Theme.ChromeRaised : Brushes.Transparent;
                ((TextBlock)chips[i].Child!).Foreground = lit ? Hikari.Theme.Text : Hikari.Theme.TextFaint;
            }
            string axes = string.Concat(Enumerable.Range(0, 3).Where(Has).Select(i => "XYZ"[i]));
            ranges.Children.Clear();
            ranges.Margin = default;
            string[] said = [];
            if (axes.Length > 0 && freedom is { Limited: true, Least: { } least, Most: { } most })
            {
                said = [.. Enumerable.Range(0, 3).Where(Has).Select(i => Range(least[i], most[i]))];
                if (said.Length > 1)
                {
                    ranges.Margin = new Thickness(0, 2, 0, 4);
                    for (int i = 0, at = 0; i < 3; i++)
                        if (Has(i))
                        {
                            TextBlock letter = Line(Hikari.Theme.AxisInks[i], Hikari.Theme.MonoFont, size: Hikari.Theme.SmallFontSize), range = Line(Hikari.Theme.TextRow, Hikari.Theme.MonoFont, size: Hikari.Theme.SmallFontSize);
                            (letter.Text, letter.Width, range.Text) = ("XYZ"[i].ToString(), 14, said[at++]);
                            ranges.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 0, 0), Children = { letter, range } });
                        }
                }
            }
            beside.Text = said.Length == 1 ? said[0] : said.Length == 0 && axes.Length > 0 && freedom.Limited ? "Limited" : "";
            Said = string.Join(' ', new[] { axes, said.Length > 1 ? string.Join(", ", said) : beside.Text }.Where(part => part.Length > 0));

            // One held at nought both ways can't, whatever its flag says: a door's that only turns about Z.
            bool Has(int axis) => ((int)freedom.Axes & 1 << axis) != 0
                && !(freedom is { Limited: true, Least: { } low, Most: { } high } && MathF.Abs(low[axis]) < .001f && MathF.Abs(high[axis]) < .001f);
        }

        private string Range(float least, float most)
        {
            string format = unit == "°" ? "0.#" : "0.###";
            return $"{Number(least, format)}{unit} to {Number(most, format)}{unit}";
        }
    }
}
