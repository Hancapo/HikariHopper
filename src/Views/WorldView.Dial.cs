using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using HikariHopper.Core;
using HikariHopper.Rendering;
using HikariHopper.Rendering.World;

namespace HikariHopper.Views;

// The dial under what follows the pointer: an arrow the way it faces and, for a moment as the wheel turns it, how far it
// has turned, on a ring with the wheel's steps.
internal sealed partial class WorldView
{
    // How long the dial stays after the wheel last turned, and how long it and its arrow take to come and go, in seconds.
    private const float DialStays = 1, DialComes = .08f, DialGoes = .3f;

    // The point what's carried turns about and the way out of what it's on, while it stands on something.
    private (Vector3 Centre, Vector3 Normal)? turnsAbout;
    private TurnDial? dial;
    private float dialStays, dialShown, arrowShown;
    private (string Text, double Scale) dialSays;

    // How far the wheel has turned what's carried, in degrees, and between its steps.
    private ref float Turned => ref (connectors.Target is not null ? ref twist : ref carried is null ? ref grabbedTurn : ref turn);
    private static float WheelStep => WorldToolSettings.SnapStep(WorldTool.Rotate) ?? TurnStep;

    internal void DrawDial(ViewportRenderer renderer, float seconds)
    {
        dialStays = Math.Max(0, dialStays - seconds);
        bool stands = Carrying && turnsAbout is not null;
        if (turnsAbout is var (centre, normal) && Carrying)
        {
            (int width, int height) = Viewport.SurfaceSize;
            // By an end, it's how far the joint is rolled: from the end's up, round the way through it.
            bool rolls = connectors.Target is not null;
            Matrix4x4 facing = rolls ? Matrix4x4.CreateWorld(Vector3.Zero, normal, -pieceEnds[entry].Transformed(carriedAt).Up) : Facing();
            dial = TurnDial.Of(centre, normal, facing, Turned, WheelStep, rolls ? pieceEnds[entry].Width * .7f : ReachRound(renderer, centre, normal),
                renderer.Camera, width, height);
        }
        // The arrow alone while it's only moved; by an end, where which way it faces is plain, with the rest.
        dialShown = Ease(dialShown, stands && dialStays > 0);
        arrowShown = Ease(arrowShown, stands && (connectors.Target is null || dialStays > 0));
        if (dial is not { } drawn)
            return;
        if (dialShown > 0)
            SayTurned(renderer);
        renderer.ShowDial(drawn, dialShown, arrowShown);
        if (dialShown <= 0 && arrowShown <= 0)
            dial = null;

        // On its back, say, its front is the way out: the arrow is up it instead.
        Matrix4x4 Facing() => surfaceOffset is null || pieceEnds.Length > 0 || side is SurfaceSide.Bottom or SurfaceSide.Top ? carriedAt
            : Matrix4x4.CreateRotationZ(MathF.PI) * Matrix4x4.Transpose(WorldSurface.Laid(side)) * carriedAt;

        float Ease(float now, bool on) => Math.Clamp(now + (on ? seconds / DialComes : -seconds / DialGoes), 0, 1);
    }

    // How far what's carried reaches round where it turns.
    private float ReachRound(ViewportRenderer renderer, Vector3 centre, Vector3 normal) =>
        (carried is { } one ? [(one.Node, -1)] : grabbed.Select(each => (each.Pick.Node, each.Pick.Instance)))
            .Max(each => renderer.WorldReach(each.Item1.Asset, renderer.WorldTransformOf(each.Item1, each.Item2), centre, normal)) * 1.08f;

    // The angle, as the view's other readings are written, drawn with the dial so that it keeps up with it.
    private void SayTurned(ViewportRenderer renderer)
    {
        // Let go of, it says what it said.
        if (!Carrying && dialSays.Text is not null)
            return;
        var says = ((Turned % 360).ToString("0.##", CultureInfo.InvariantCulture) + "°", TopLevel.GetTopLevel(this)?.RenderScaling ?? 1);
        if (says == dialSays)
            return;
        dialSays = says;
        var label = new Border
        {
            Background = Hikari.Theme.InsetBg, BorderBrush = Hikari.Theme.BorderHard, BorderThickness = new Thickness(1), CornerRadius = Hikari.Theme.ControlCorner,
            Padding = new Thickness(9, 4), Child = new TextBlock { Text = says.Item1, FontFamily = Hikari.Theme.MonoFont, FontSize = Hikari.Theme.FontSize, Foreground = Hikari.Theme.Text },
        };
        // The world is behind it, not a window's flat colour.
        TextOptions.SetTextRenderingMode(label, TextRenderingMode.Antialias);
        var (pixels, width, height) = DragCountBadge.Render(label, says.Item2);
        renderer.ShowDialLabel(pixels, width, height);
    }
}
