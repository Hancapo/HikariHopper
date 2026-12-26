using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using HikariHopper.Core;

namespace HikariHopper.Views;

/// <summary>
/// The World side's strip at the foot of its view, under the toolbar's tools (mockup A): the selected placement's name,
/// then what the tool in hand works on, axis by axis in the gizmo's colours (its position in world coordinates, its
/// rotation in degrees, or its scale), the axes it follows and its snap step. With nothing selected it isn't shown.
/// </summary>
internal sealed class WorldValuesStrip : Border
{
    private static readonly IBrush XInk = new SolidColorBrush(Color.Parse("#E5534B")).ToImmutable();
    private static readonly IBrush YInk = new SolidColorBrush(Color.Parse("#7BC96F")).ToImmutable();
    private static readonly IBrush ZInk = new SolidColorBrush(Color.Parse("#5E8BD0")).ToImmutable();

    private readonly TextBlock text = new()
    {
        FontFamily = Ui.Theme.MonoFont,
        FontSize = Ui.Theme.SmallFontSize,
        VerticalAlignment = VerticalAlignment.Center,
        Foreground = Ui.Theme.TextRow,
    };

    public WorldValuesStrip()
    {
        Background = Ui.Theme.InsetBg;
        BorderBrush = Ui.Theme.BorderHard;
        BorderThickness = new Thickness(1);
        CornerRadius = Ui.Theme.ControlCorner;
        Padding = new Thickness(12, 5);
        Child = text;
    }

    /// <summary>What it says now, for tests.</summary>
    internal string Text => string.Concat(text.Inlines!.OfType<Run>().Select(run => run.Text));

    /// <summary>
    /// Shows the selected placement's values for the tool in hand: its name and its transform. Of
    /// <paramref name="several"/>, where the middle of them is, whatever the tool.
    /// </summary>
    public void Show(string name, Matrix4x4 transform, bool several = false)
    {
        text.Inlines!.Clear();
        Add(name, Ui.Theme.Text);
        Gap();
        Add("|", Ui.Theme.BorderSoft);
        Gap();
        Matrix4x4.Decompose(transform, out Vector3 scale, out Quaternion rotation, out Vector3 position);
        WorldTool tool = WorldToolSettings.Tool;
        (string label, Vector3 value, string format) = tool switch
        {
            _ when several => ("Middle", position, "0.00"),
            WorldTool.Rotate => ("Rotation", EulerDegrees(rotation), "0.0°"),
            WorldTool.Scale => ("Scale", scale, "0.00"),
            _ => ("Position", position, "0.00"),
        };
        Add(label, Ui.Theme.TextDim);
        foreach ((string axis, float component, IBrush ink) in new[] { ("X", value.X, XInk), ("Y", value.Y, YInk), ("Z", value.Z, ZInk) })
        {
            Gap();
            Add(axis + " ", ink);
            Add(component.ToString(format, CultureInfo.InvariantCulture), Ui.Theme.TextRow);
        }
        if (tool == WorldTool.Select)
            return;
        Gap();
        // Scale is always along the placement's own axes.
        Add(tool == WorldTool.Scale || WorldToolSettings.Local ? "Local" : "World", Ui.Theme.Selection);
        if (WorldToolSettings.SnapStep(tool) is { } step)
        {
            Gap();
            string unit = tool switch { WorldTool.Rotate => "°", WorldTool.Move => " m", _ => "" };
            Add("snap " + step.ToString("0.###", CultureInfo.InvariantCulture) + unit, Ui.Theme.TextDim);
        }
    }

    private void Add(string value, IBrush ink) => text.Inlines!.Add(new Run(value) { Foreground = ink });

    private void Gap() => text.Inlines!.Add(new Run("   "));

    /// <summary>
    /// A rotation as angles in degrees about X, Y and Z, applied in that order (as the game's entity rotations read):
    /// the heading about Z, then the pitch and roll.
    /// </summary>
    internal static Vector3 EulerDegrees(Quaternion q)
    {
        // Row-vector rotation: X first, then Y, then Z.
        double sinX = 2 * (q.W * q.X + q.Y * q.Z), cosX = 1 - 2 * (q.X * q.X + q.Y * q.Y);
        double sinY = Math.Clamp(2 * (q.W * q.Y - q.Z * q.X), -1, 1);
        double sinZ = 2 * (q.W * q.Z + q.X * q.Y), cosZ = 1 - 2 * (q.Y * q.Y + q.Z * q.Z);
        // A hair off nought reads as nought, not -0.0°.
        static float Degrees(double radians)
        {
            float degrees = (float)(radians * 180 / Math.PI);
            return Math.Abs(degrees) < 0.05f ? 0 : degrees;
        }
        return new Vector3(Degrees(Math.Atan2(sinX, cosX)), Degrees(Math.Asin(sinY)), Degrees(Math.Atan2(sinZ, cosZ)));
    }
}
