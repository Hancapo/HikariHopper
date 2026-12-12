using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using HikariHopper.Core;

namespace HikariHopper.Views.Controls;

/// <summary>
/// The mark of a game's edition (<see cref="GameCatalog"/>), its numeral in a flat slab serif, as its module draws it
/// (<see cref="GameModule.Mark"/>) in the edition's colour: GTA V's V, sand for Legacy and green for Enhanced; Red Dead
/// Redemption 2's II, in rust.
/// </summary>
public sealed class EditionMark : Control
{
    public static readonly StyledProperty<string> EditionProperty =
        AvaloniaProperty.Register<EditionMark, string>(nameof(Edition), "");

    // Each game's numeral, parsed once.
    private static readonly Dictionary<GameModule, Geometry> Numerals =
        GameCatalog.Modules.ToDictionary(module => module, module => Geometry.Parse(module.Mark));

    // Each edition's colour.
    private static readonly Dictionary<string, IBrush> Colours = GameCatalog.Editions.ToDictionary(
        edition => edition.Id, IBrush (edition) => new ImmutableSolidColorBrush(Color.Parse(edition.MarkColour)));

    // The box every numeral is fitted into, a little margin around it.
    private static readonly Rect Frame = new(0.6, 1.8, 14.8, 13.2);

    static EditionMark()
    {
        AffectsRender<EditionMark>(EditionProperty);
        AutomationProperties.AccessibilityViewProperty.OverrideDefaultValue<EditionMark>(AccessibilityView.Raw);
    }

    /// <summary>The edition's id; the first game's last edition's look (GTA V Legacy's) when it's none of them.</summary>
    public string Edition
    {
        get => GetValue(EditionProperty);
        set => SetValue(EditionProperty, value);
    }

    /// <summary>The edition drawn: this one, or the first game's last.</summary>
    internal GameEditionInfo Shown => GameCatalog.Edition(Edition) ?? GameCatalog.Games[0].Editions[^1];

    /// <summary>The numeral drawn, its game's mark.</summary>
    public Geometry Numeral => Numerals[Shown.Game.Module];

    /// <summary>The colour it's drawn in, its edition's.</summary>
    public IBrush Fill => Colours[Shown.Id];

    protected override Size MeasureOverride(Size availableSize) => new(16, 16);

    public override void Render(DrawingContext context)
    {
        double scale = Math.Min(Bounds.Width / Frame.Width, Bounds.Height / Frame.Height);
        double left = (Bounds.Width - Frame.Width * scale) / 2 - Frame.X * scale;
        double top = (Bounds.Height - Frame.Height * scale) / 2 - Frame.Y * scale;
        using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(left, top)))
            context.DrawGeometry(Fill, null, Numeral);
    }
}
