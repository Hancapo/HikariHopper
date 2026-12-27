using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using HikariHopper.Rendering;
using HikariHopper.Views.Controls;

namespace HikariHopper.Views;

/// <summary>
/// A bone's properties, to read: its tag and place in the skeleton, the bone it hangs from (a click goes to it), where it
/// is from it, and about and along which axes it can move, with how far where the file says so.
/// </summary>
internal sealed class BoneProperties : UserControl
{
    /// <summary>The colour of a bone's icon: the bones' own on the model.</summary>
    internal static readonly IImmutableSolidColorBrush Ink = new ImmutableSolidColorBrush(Color.FromRgb((byte)BoneShapes.Colour, (byte)(BoneShapes.Colour >> 8), (byte)(BoneShapes.Colour >> 16)));

    private const double LabelWidth = 56;

    private readonly TextBlock name = Line(Ui.Theme.Text, Ui.Theme.UiFont, FontWeight.Bold);
    private readonly TextBlock tag = Line(Ui.Theme.TextRow, Ui.Theme.MonoFont);
    private readonly TextBlock index = Line(Ui.Theme.TextRow, Ui.Theme.MonoFont);
    private readonly TextBlock parent = Line(Ui.Theme.TextRow, Ui.Theme.UiFont);
    private readonly Grid tagRow;
    private readonly TextBlock[][] placement = [.. Enumerable.Range(0, 3).Select(_ => Enumerable.Range(0, 3).Select(_ => Line(Ui.Theme.TextRow, Ui.Theme.MonoFont, size: Ui.Theme.SmallFontSize)).ToArray())];
    private readonly Freedom[] freedoms = [new("°"), new(" m"), new("×")];
    private readonly Control body;
    private readonly TextBlock none = new()
    {
        Text = "Click a bone, here or on the model, to see its properties.",
        FontFamily = Ui.Theme.UiFont, FontSize = Ui.Theme.FontSize, Foreground = Ui.Theme.TextDim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(10, 6),
    };
    private readonly List<Grid> rows = [];

    public BoneProperties()
    {
        ClipToBounds = true;
        AutomationProperties.SetName(this, "Bone");
        Copy = new ChromeToolButton { Width = 24, Height = 24, Bordered = false, InWell = true, CornerRadius = Ui.Theme.InnerCorner, IconKind = "copy", IconSize = 13, IconThickness = 1.5, Focusable = false };
        ThemedToolTip.Set(Copy, "Copy name  (Ctrl+C)");
        AutomationProperties.SetName(Copy, "Copy name");
        Copy.Click += (_, _) => CopyName();
        DockPanel.SetDock(Copy, Dock.Right);
        var icon = new LucideIcon { IconName = "bone", Width = 14, Height = 14, Weight = 1.6, Stroke = Ui.Theme.Selection, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) };
        DockPanel.SetDock(icon, Dock.Left);
        parent.Background = Brushes.Transparent;
        parent.HorizontalAlignment = HorizontalAlignment.Left;
        parent.PointerPressed += (_, e) =>
        {
            if (parent.Cursor is null || !e.GetCurrentPoint(parent).Properties.IsLeftButtonPressed)
                return;
            ParentRequested?.Invoke();
            e.Handled = true;
        };
        body = SkeletonPanel.Quiet(new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Content = new StackPanel
            {
                Margin = new Thickness(10, 0, 8, 8),
                Children =
                {
                    new DockPanel { Height = 24, Children = { icon, Copy, name } },
                    (tagRow = Row("Tag", tag)),
                    Row("Index", index),
                    Row("Parent", parent),
                    Section("PLACEMENT"),
                    Row("Position", Axes(placement[0]), 26),
                    Row("Rotation", Axes(placement[1]), 26),
                    Row("Scale", Axes(placement[2]), 26),
                    Section("CAN MOVE"),
                    Row("Rotate", freedoms[0], double.NaN),
                    Row("Slide", freedoms[1], double.NaN),
                    Row("Scale", freedoms[2], double.NaN),
                },
            },
        });
        SmoothScrolling.Attach((ScrollViewer)body);
        ThemedToolTip.Set(rows[4], "Where it is from the bone it hangs from, in metres");
        ThemedToolTip.Set(rows[5], "How it's turned from the bone it hangs from, in degrees: about X first, then Y, then Z");
        Content = new Panel { Children = { body, none } };
        Show(null, 0);
    }

    /// <summary>The bone's parent was clicked.</summary>
    public event Action? ParentRequested;

    internal ChromeToolButton Copy { get; }

    /// <summary>The bone shown; none while none is picked.</summary>
    internal SceneBone? Bone { get; private set; }

    /// <summary>What the parent says; for tests.</summary>
    internal string ParentText => parent.Text ?? "";

    /// <summary>Position, rotation and scale as shown, X, Y and Z of each; for tests.</summary>
    internal IReadOnlyList<string[]> Placement => [.. placement.Select(line => line.Select(value => value.Text ?? "").ToArray())];

    /// <summary>How it can rotate, slide and scale, as shown: the axes lit, and the limits; for tests.</summary>
    internal IReadOnlyList<string> Moves => [.. freedoms.Select(each => each.Said)];

    internal void CopyName()
    {
        if (Bone is { } bone)
            _ = Infrastructure.AppServices.Clipboard.SetTextAsync(bone.Name);
    }

    /// <summary>Asks for the parent, as a click on it does.</summary>
    internal void GoToParent() => ParentRequested?.Invoke();

    /// <summary>Shows a bone; no skeleton says how to pick one.</summary>
    public void Show(SceneSkeleton? skeleton, int at)
    {
        Bone = skeleton?.Bones[at];
        body.IsVisible = Bone is not null;
        none.IsVisible = Bone is null;
        if (Bone is not { } bone)
            return;
        name.Text = bone.Name;
        ThemedToolTip.Set(name, bone.Name);
        tag.Text = bone.Tag.ToString(CultureInfo.InvariantCulture);
        index.Text = bone.Index.ToString(CultureInfo.InvariantCulture);
        int above = skeleton!.Above(at);
        parent.Text = above >= 0 ? skeleton.Bones[above].Name : "None";
        parent.Foreground = above >= 0 ? Ink : Ui.Theme.TextFaint;
        parent.Cursor = above >= 0 ? new Cursor(StandardCursorType.Hand) : null;
        Put(placement[0], bone.Position, "0.###");
        Put(placement[1], WorldValuesStrip.EulerDegrees(bone.Rotation), "0.#");
        Put(placement[2], bone.Scale, "0.###");
        freedoms[0].Show(bone.Rotates);
        freedoms[1].Show(bone.Slides);
        freedoms[2].Show(bone.Scales);

        static void Put(TextBlock[] into, Vector3 value, string format)
        {
            for (int i = 0; i < 3; i++)
                into[i].Text = Number(value[i], format);
        }
    }

    // As a person writes it: with a true minus, and never minus nought.
    private static string Number(float value, string format)
    {
        string text = value.ToString(format, CultureInfo.InvariantCulture);
        return text.TrimStart('-').All(each => each is '0' or '.') ? "0" : text.Replace('-', '−');
    }

    // The three axes' values in wells, each led by its letter in its colour.
    private static Grid Axes(TextBlock[] values)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*"), ColumnSpacing = 4 };
        for (int i = 0; i < 3; i++)
        {
            TextBlock letter = Line(ObjectProperties.AxisInks[i], Ui.Theme.MonoFont, size: Ui.Theme.SmallFontSize);
            letter.Text = "XYZ"[i].ToString();
            letter.TextTrimming = TextTrimming.None;
            DockPanel.SetDock(letter, Dock.Left);
            values[i].HorizontalAlignment = HorizontalAlignment.Right;
            var well = new Border
            {
                Height = 22, Padding = new Thickness(5, 0), CornerRadius = Ui.Theme.ControlCorner, Background = Ui.Theme.InsetBg, VerticalAlignment = VerticalAlignment.Center,
                Child = new DockPanel { Children = { letter, values[i] } },
            };
            Grid.SetColumn(well, i);
            grid.Children.Add(well);
        }
        return grid;
    }

    private Grid Row(string label, Control value, double height = 22)
    {
        var grid = new Grid { ColumnDefinitions = [new ColumnDefinition(LabelWidth, GridUnitType.Pixel), new ColumnDefinition(1, GridUnitType.Star)], Height = height, Background = Brushes.Transparent };
        TextBlock about = Line(Ui.Theme.TextDim, Ui.Theme.UiFont);
        about.Text = label;
        if (double.IsNaN(height))
        {
            about.VerticalAlignment = VerticalAlignment.Top;
            about.Margin = new Thickness(0, 3, 0, 0);
        }
        Grid.SetColumn(value, 1);
        grid.Children.Add(about);
        grid.Children.Add(value);
        rows.Add(grid);
        return grid;
    }

    private static TextBlock Section(string text)
    {
        TextBlock line = Line(Ui.Theme.TextDim, Ui.Theme.MonoFont, FontWeight.Bold, Ui.Theme.CapsFontSize);
        line.Text = text;
        line.LetterSpacing = 1.2;
        line.Margin = new Thickness(0, 10, 0, 4);
        return line;
    }

    private static TextBlock Line(IBrush ink, FontFamily font, FontWeight weight = FontWeight.Normal, double? size = null) => new()
    {
        FontFamily = font, FontSize = size ?? Ui.Theme.FontSize, Foreground = ink, FontWeight = weight, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
    };

    // One way a bone can move: a chip for each axis, lit where it can, and how far. One range goes beside the chips, and
    // several under them, each led by its axis.
    private sealed class Freedom : StackPanel
    {
        private readonly string unit;
        private readonly Border[] chips;
        private readonly TextBlock beside = Line(Ui.Theme.TextRow, Ui.Theme.MonoFont, size: Ui.Theme.SmallFontSize);
        private readonly StackPanel ranges = new() { Spacing = 2 };

        public Freedom(string unit)
        {
            this.unit = unit;
            chips = [.. "XYZ".Select(letter =>
            {
                TextBlock text = Line(Ui.Theme.TextFaint, Ui.Theme.MonoFont, size: Ui.Theme.SmallFontSize);
                text.Text = letter.ToString();
                text.HorizontalAlignment = HorizontalAlignment.Center;
                return new Border { Width = 22, Height = 18, CornerRadius = Ui.Theme.InnerCorner, Child = text };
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
                chips[i].Background = lit ? Ui.Theme.ChromeRaised : Brushes.Transparent;
                ((TextBlock)chips[i].Child!).Foreground = lit ? Ui.Theme.Text : Ui.Theme.TextFaint;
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
                            TextBlock letter = Line(ObjectProperties.AxisInks[i], Ui.Theme.MonoFont, size: Ui.Theme.SmallFontSize), range = Line(Ui.Theme.TextRow, Ui.Theme.MonoFont, size: Ui.Theme.SmallFontSize);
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
