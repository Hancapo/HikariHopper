using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace HikariHopper.Views.Controls;

/// <summary>
/// A weather's picture, in colours of its own: a yellow sun, a blue rain. Drawn on a 24x24 grid as the Lucide icons are,
/// each part a line with a faint fill of its colour.
/// </summary>
internal sealed class WeatherIcon : Control
{
    private const uint Sun = 0xFFF6C95C, Cloud = 0xFFC6D2EC, Dark = 0xFF8D99BD, Rain = 0xFF6DB3F2, Snow = 0xFFE2EEFF, Bolt = 0xFFFFD84D, Fog = 0xFFA7B2CB,
        Haze = 0xFFC9A873, Orange = 0xFFF2934A, Green = 0xFF79C98A, Red = 0xFFE8736A;

    // A cloud over what falls from it, one alone, and one in front of the sun.
    private const string High = "M7 15a4 4 0 0 1-.6-7.95A5.5 5.5 0 0 1 16.9 6.6 4.25 4.25 0 0 1 17 15Z",
        Alone = "M7 18.5a4 4 0 0 1-.6-7.95A5.5 5.5 0 0 1 16.9 10.1 4.25 4.25 0 0 1 17 18.5Z",
        Front = "M13 21H7a5 5 0 1 1 4.9-6H13a3 3 0 0 1 0 6Z",
        Behind = "M12 1.8v1.7M4.93 4.4l1.3 1.3M20.2 11.5h1.7M19.07 4.4l-1.3 1.3M15.947 12a4 4 0 0 0-5.925-4.1",
        Pumpkin = "M12 8c-1.6-1.3-4-1.2-5.6.2C4.4 9.8 4 12 4 14c0 3.6 2.6 6.5 5.4 6.5 1 0 1.7-.4 2.6-.4s1.6.4 2.6.4c2.8 0 5.4-2.9 5.4-6.5 0-2-.4-4.2-2.4-5.8C16 6.8 13.6 6.7 12 8Z",
        Face = "M8 13.2l1.6-2.2 1.5 2.2ZM16 13.2l-1.6-2.2-1.5 2.2ZM8 16.2c2.4 1.9 5.6 1.9 8 0", Stem = "M12 8c0-2 .6-3.6 2.4-4.6",
        Flake = "M12 2.5v19M3.8 7.2l16.4 9.6M20.2 7.2 3.8 16.8M9.6 4.2 12 6.4l2.4-2.2M9.6 19.8l2.4-2.2 2.4 2.2M3.6 10.4l3.1-1-.7-3.2M20.4 13.6l-3.1 1 .7 3.2M20.4 10.4l-3.1-1 .7-3.2M3.6 13.6l3.1 1-.7 3.2";

    // Each picture's parts: the colour, the path, how strongly it's filled, and how thick its line is beside the others'.
    private static readonly Dictionary<string, (uint Ink, string Path, double Fill, double Weight)[]> Pictures = new()
    {
        ["sunny"] = [(Sun, "M7.4 12a4.6 4.6 0 1 0 9.2 0a4.6 4.6 0 1 0-9.2 0", .45, 1), (Sun, "M12 1.8v2.4M12 19.8v2.4M1.8 12h2.4M19.8 12h2.4M4.8 4.8l1.7 1.7M17.5 17.5l1.7 1.7M19.2 4.8l-1.7 1.7M6.5 17.5l-1.7 1.7", 0, 1)],
        ["clear"] = [(Sun, "M6.8 12a5.2 5.2 0 1 0 10.4 0a5.2 5.2 0 1 0-10.4 0", .25, 1), (Sun, "M12 3.2v.01M12 20.8v.01M3.2 12h.01M20.8 12h.01M5.8 5.8h.01M18.2 18.2h.01M18.2 5.8h.01M5.8 18.2h.01", 0, 1.25)],
        ["clouds"] = [(Sun, Behind, 0, 1), (Cloud, Front, .22, 1)],
        ["smog"] = [(Haze, "M7.6 13.5a4.6 4.6 0 1 1 8.8 0", .3, 1), (Haze, "M12 3v1.6M4.6 6.4l1.2 1.2M19.4 6.4l-1.2 1.2M3 13.5h18M6 17h12M9 20.5h6", 0, 1)],
        ["fog"] = [(Cloud, High, .22, 1), (Fog, "M4 18.2h16M7 21.6h10", 0, 1)],
        ["overcast"] = [(Dark, "M21.8 10.5a3 3 0 0 0-3-3h-2.2A5.5 5.5 0 0 0 6 7.6", 0, 1), (Cloud, "M17.3 20.5H9a6.4 6.4 0 1 1 6.2-8.3h2.1a4.15 4.15 0 1 1 0 8.3Z", .22, 1)],
        ["rain"] = [(Cloud, High, .22, 1), (Rain, "M8 18l-1 3.4M12.5 18l-1 3.4M17 18l-1 3.4", 0, 1.1)],
        ["thunder"] = [(Dark, High, .3, 1), (Bolt, "M13 11.5l-3.2 5h4.2l-3 5", 0, 1.1), (Rain, "M6.6 18l-.8 2.6M18 18l-.8 2.6", 0, 1.1)],
        ["clearing"] = [(Sun, Behind, 0, 1), (Cloud, "M13 18H7a5 5 0 1 1 4.9-6H13a3 3 0 0 1 0 6Z", .22, 1), (Rain, "M7 20.6l-.4 1.4M11.5 20.6l-.4 1.4", 0, 1.1)],
        ["neutral"] = [(Dark, Alone, .25, 1)],
        ["snow"] = [(Cloud, High, .22, 1), (Snow, "M7.5 18.2h.01M12 19.4h.01M16.5 18.2h.01M9.7 21.8h.01M14.3 21.8h.01", 0, 1.5)],
        ["blizzard"] = [(Rain, "M2.5 8h9.3A2.3 2.3 0 1 0 9.6 5M2.5 12h16A2.7 2.7 0 1 0 16 8.3M2.5 16h10a2.3 2.3 0 1 1-2.2 3", 0, 1), (Snow, "M4.5 4.2h.01M17 16.4h.01M20.4 19.6h.01M5.2 20h.01", 0, 1.5)],
        ["snowlight"] = [(Snow, Flake, 0, .85)],
        ["xmas"] = [(Green, "M12 4.2 7.2 10h2.2L5.8 15h2.6L4.6 20h14.8L15.6 15h2.6L14.6 10h2.2Z", .3, 1), (Sun, "M12 2.4v.01", 0, 1.8), (Red, "M10.6 12.8h.01M13.8 15.4h.01M9.4 17.6h.01", 0, 1.25), (Haze, "M12 20v2.4", 0, 1.2)],
        ["halloween"] = [(Orange, Pumpkin, .35, 1), (Bolt, Face, .5, .8), (Green, Stem, 0, 1.2)],
        ["halloween-rain"] = [(Orange, "s" + Pumpkin, .35, 1), (Bolt, "s" + Face, .5, .7), (Green, "s" + Stem, 0, 1.1), (Rain, "M7.6 19l-.8 2.8M12.4 19l-.8 2.8M17.2 19l-.8 2.8", 0, 1.1)],
        ["halloween-snow"] = [(Orange, "s" + Pumpkin, .35, 1), (Bolt, "s" + Face, .5, .7), (Green, "s" + Stem, 0, 1.1), (Snow, "M7 19h.01M12 19.6h.01M17 19h.01M9.5 22h.01M14.5 22h.01", 0, 1.5)],
    };

    public static readonly StyledProperty<string> IconNameProperty = AvaloniaProperty.Register<WeatherIcon, string>(nameof(IconName), "");

    private static readonly Dictionary<(string Name, double Span), (Geometry Shape, IBrush? Fill, IPen Line)[]> Made = [];

    static WeatherIcon()
    {
        AffectsRender<WeatherIcon>(IconNameProperty);
        AutomationProperties.AccessibilityViewProperty.OverrideDefaultValue<WeatherIcon>(AccessibilityView.Raw);
    }

    public string IconName
    {
        get => GetValue(IconNameProperty);
        set => SetValue(IconNameProperty, value);
    }

    /// <summary>Every weather there's a picture of.</summary>
    internal static IEnumerable<string> Names => Pictures.Keys;

    /// <summary>Whether there's a picture of this name.</summary>
    internal static bool Has(string name) => Pictures.ContainsKey(name);

    protected override Size MeasureOverride(Size availableSize) => new(20, 20);

    public override void Render(DrawingContext context)
    {
        double span = Math.Min(Bounds.Width, Bounds.Height);
        if (span <= 0 || !Has(IconName))
            return;
        if (!Made.TryGetValue((IconName, span), out var parts))
            Made[(IconName, span)] = parts = [.. Pictures[IconName].Select(part => Make(part, span))];
        foreach (var (shape, fill, line) in parts)
            context.DrawGeometry(fill, line, shape);
    }

    // Lines of 1.7 of the grid's units; a path that begins with s is drawn smaller, leaving room under it.
    private static (Geometry, IBrush?, IPen) Make((uint Ink, string Path, double Fill, double Weight) part, double span)
    {
        bool small = part.Path[0] == 's';
        Geometry shape = Geometry.Parse(small ? part.Path[1..] : part.Path);
        double scale = span / 24;
        shape.Transform = new MatrixTransform(small ? Matrix.CreateScale(.8 * scale, .8 * scale) * Matrix.CreateTranslation(2.4 * scale, -.9 * scale) : Matrix.CreateScale(scale, scale));
        Color ink = Color.FromUInt32(part.Ink);
        return (shape, part.Fill > 0 ? new ImmutableSolidColorBrush(ink, part.Fill) : null,
            new ImmutablePen(new ImmutableSolidColorBrush(ink), 1.7 * scale * part.Weight, null, PenLineCap.Round, PenLineJoin.Round));
    }
}
