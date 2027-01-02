using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace Hikari;

/// <summary>
/// Shared design tokens, ported one-to-one from the former <c>theme/Theme.qml</c> singleton.
/// Views reference these through <c>{x:Static h:Theme.Name}</c>; never inline a literal
/// colour or metric that already has a token here.
/// </summary>
public static class Theme
{
    // Palette. The four base colours come from the reference character's
    // uniform: navy coat, blue piping, white gloves, pale green hair. Brass is
    // the fifth, taken from the cap badge and the coat buttons.
    //   #2C2D43 navy   #FFFBFF white   #4C7ECB blue   #D1F0AA green   #D0A94C brass
    // Every grey below is derived from the navy's hue; none of them is neutral.

    // Surfaces, darkest to lightest.
    public static IImmutableSolidColorBrush WindowBg { get; } = Hex(ThemeColours.WindowBg);      // the base the panels float on, a step below them
    public static IImmutableSolidColorBrush RailPatternInk { get; } = Hex("#202235"); // the start page's railway pattern, just above the base

    /// <summary>A soft clearing in the railway pattern, so none of it runs under what stands over it.</summary>
    public static IImmutableBrush RailPatternClearing { get; } = new RadialGradientBrush
    {
        GradientStops =
        {
            new GradientStop(Color.Parse("#F2121322"), 0),
            new GradientStop(Color.Parse("#80121322"), .65),
            new GradientStop(Color.Parse("#00121322"), 1),
        },
    }.ToImmutable();
    public static IImmutableSolidColorBrush WindowChrome { get; } = Hex(ThemeColours.WindowChrome);  // hard seams and sunken wells
    public static IImmutableSolidColorBrush AppBg { get; } = Hex("#1E1F30");         // the list canvas
    public static IImmutableSolidColorBrush PanelBg { get; } = Hex("#1E1F30");
    public static IImmutableSolidColorBrush TabActive { get; } = Hex("#1E1F30");     // active tab merges into the canvas
    public static IImmutableSolidColorBrush TabStripBg { get; } = Hex("#121322");    // the strip the tabs hang from: the base, so tabs stand out
    public static IImmutableSolidColorBrush ListHeaderBg { get; } = Hex("#2A2C44");  // column titles over the list canvas, a step above it
    public static IImmutableSolidColorBrush ChromeBg { get; } = Hex(ThemeColours.ChromeBg);      // menu, toolbars, headers, status
    public static IImmutableSolidColorBrush SidebarBg { get; } = Hex("#2C2D43");
    public static IImmutableSolidColorBrush NavigationBg { get; } = Hex("#2C2D43");
    public static IImmutableSolidColorBrush InsetBg { get; } = Hex("#161623");       // sunken fields, below the chrome and the list alike
    public static IImmutableSolidColorBrush ChromeRaised { get; } = Hex("#33354C");  // menus, inactive tabs, raised buttons
    public static IImmutableSolidColorBrush TabBg { get; } = Hex("#33354C");
    public static IImmutableSolidColorBrush HoverBg { get; } = Hex("#2F3048");       // hover inside the list
    public static IImmutableSolidColorBrush HoverChrome { get; } = Hex("#3A3C55");   // hover on chrome buttons

    // Lines. BorderHard is the dark seam every panel sits behind, Border is the
    // visible rule, Guide is the dotted tree guide.
    public static IImmutableSolidColorBrush BorderHard { get; } = Hex("#1B1C2C");
    public static IImmutableSolidColorBrush Border { get; } = Hex(ThemeColours.Border);
    public static IImmutableSolidColorBrush BorderSoft { get; } = Hex("#33354C");
    public static IImmutableSolidColorBrush Guide { get; } = Hex("#4A4C68");
    public static IImmutableSolidColorBrush Bevel { get; } = Rgba(1, 0.984, 1, 0.07);  // 1px highlight on a top edge

    // Ink.
    public static IImmutableSolidColorBrush Text { get; } = Hex("#FFFBFF");
    public static IImmutableSolidColorBrush TextRow { get; } = Hex(ThemeColours.TextRow);       // unselected row text
    public static IImmutableSolidColorBrush TextDim { get; } = Hex("#A8AABF");       // 4.5:1 on every surface, hovered buttons included
    public static IImmutableSolidColorBrush TextFaint { get; } = Hex(ThemeColours.TextFaint);     // 4.5:1 on the list, fields, chrome and hovered rows

    // Blue: what a package is, plus the piping on the window frame and the
    // active tab. Deliberately never the selection.
    public static IImmutableSolidColorBrush Accent { get; } = Hex(ThemeColours.Accent);     // 3:1 as a mark on raised and hovered chrome
    public static IImmutableSolidColorBrush BorderAccent { get; } = Hex("#5E8BD0");
    public static IImmutableSolidColorBrush AccentWash { get; } = Rgba(0.369, 0.545, 0.816, 0.30);
    public static IImmutableSolidColorBrush AccentMuted { get; } = Rgba(0.369, 0.545, 0.816, 0.55);

    // Green: what is selected, and the action on it.
    public static IImmutableSolidColorBrush Selection { get; } = Hex("#D1F0AA");
    public static IImmutableSolidColorBrush SelectionText { get; } = Hex("#1B1C2C");
    public static IImmutableSolidColorBrush SelectionInk { get; } = Rgba(0.106, 0.110, 0.173, 0.74);
    public static IImmutableSolidColorBrush SelectionFaint { get; } = Rgba(0.106, 0.110, 0.173, 0.66);
    public static IImmutableSolidColorBrush SelectionWash { get; } = Rgba(0.819, 0.941, 0.667, 0.13);  // unfocused pane
    public static IImmutableSolidColorBrush SelectionRing { get; } = Rgba(0.819, 0.941, 0.667, 0.55);

    // Neutral marquee: it is the selection instrument, not selected state.
    // Green appears only on rows that the marquee has actually included.
    // Modals: the dim over the blurred window behind them.
    public static IImmutableSolidColorBrush ModalDim { get; } = Rgba(0.090, 0.094, 0.165, 0.38);
    // The loading overlay: a deeper dim, so the train and its caption stand clear of what is behind.
    public static IImmutableSolidColorBrush LoadingDim { get; } = Rgba(0.090, 0.094, 0.165, 0.78);

    public static IImmutableSolidColorBrush MarqueeFill { get; } = Rgba(0.173, 0.176, 0.263, 0.24);
    public static IImmutableSolidColorBrush MarqueeBorder { get; } = Rgba(0.776, 0.784, 0.855, 0.82);
    public static IImmutableSolidColorBrush MarqueeHatch { get; } = Rgba(0.604, 0.612, 0.706, 0.42);

    // Type inks — the identity of a FILE TYPE, carried on the icon only.
    //
    // A separate channel from the state colours above: row fills and text keep
    // their meanings, and an icon's tint says what a thing is. Blue already set
    // that precedent by marking packages, so these extend it rather than
    // contradict it.
    //
    // Every one sits at least 75 degrees from the accent blue in hue, because
    // blue is the only state colour ever painted on an icon and it must stay
    // unmistakable. All clear 4.8:1 on both the list canvas and the sidebar.
    public static IImmutableSolidColorBrush InkCode { get; } = Hex("#C98C79");   // exe, dll, asi   — hue 14
    public static IImmutableSolidColorBrush InkAsset { get; } = Hex(ThemeColours.InkAsset);  // textures, models, audio, maps — hue 141
    public static IImmutableSolidColorBrush InkData { get; } = Hex(ThemeColours.InkData);   // metadata, xml, text — hue 303

    // The files of a project, each kind its own: they're told apart in one list, where the others above would be one.
    public static IImmutableSolidColorBrush InkMap { get; } = Hex("#9AD27E");
    public static IImmutableSolidColorBrush InkArchetypes { get; } = Hex("#E0B36A");
    public static IImmutableSolidColorBrush InkModel { get; } = Hex("#7FB2E8");
    public static IImmutableSolidColorBrush InkTextures { get; } = Hex("#D793C4");
    public static IImmutableSolidColorBrush InkCollision { get; } = Hex("#E58C76");
    public static IImmutableSolidColorBrush InkNavmesh { get; } = Hex("#6CC7BE");
    public static IImmutableSolidColorBrush InkLight { get; } = Hex("#E8D88A");

    // The axes, as 3D tools colour them: on the letter before a value, never on the value.
    public static IImmutableSolidColorBrush AxisX { get; } = Hex("#E5534B");
    public static IImmutableSolidColorBrush AxisY { get; } = Hex("#7BC96F");
    public static IImmutableSolidColorBrush AxisZ { get; } = Hex("#5E8BD0");

    /// <summary>X, Y and Z's, in that order.</summary>
    public static IReadOnlyList<IBrush> AxisInks { get; } = [AxisX, AxisY, AxisZ];

    // A picture's channels: on their letters, and numbers in text wear the blue.
    public static IImmutableSolidColorBrush ChannelRed { get; } = Hex("#E8837E");
    public static IImmutableSolidColorBrush ChannelGreen { get; } = Hex("#98D684");
    public static IImmutableSolidColorBrush ChannelBlue { get; } = Hex("#7FAEEE");
    public static IImmutableSolidColorBrush ChannelAlpha { get; } = Hex("#C6C8DA");
    public static IImmutableSolidColorBrush ChannelRedDim { get; } = Hex("#B8E8837E");
    public static IImmutableSolidColorBrush ChannelGreenDim { get; } = Hex("#B898D684");
    public static IImmutableSolidColorBrush ChannelBlueDim { get; } = Hex("#B87FAEEE");
    public static IImmutableSolidColorBrush ChannelAlphaDim { get; } = Hex("#B8C6C8DA");

    /// <summary>The edge of a colour that's shown to be seen as it is, whatever it is.</summary>
    public static IImmutableSolidColorBrush SwatchEdge { get; } = Hex("#2EFFFFFF");

    // Brass: the app emblem, and search matches.
    public static IImmutableSolidColorBrush Brass { get; } = Hex(ThemeColours.Brass);
    public static IImmutableSolidColorBrush BrassOnSelection { get; } = Hex("#A26207");

    // Kept for archive-parsing failures surfaced in the status bar. Outside the
    // character palette on purpose — nothing else in the UI should be red.
    public static IImmutableSolidColorBrush Error { get; } = Hex(ThemeColours.Error);
    public static IImmutableSolidColorBrush Warning { get; } = Hex("#E0A458");   // something to fix, not a failure
    public static IImmutableSolidColorBrush Ok { get; } = Hex(ThemeColours.Ok);        // a check that passed

    public static FontFamily UiFont { get; } = new("avares://Hikari.Avalonia/Assets/Fonts#Archivo");
    public static FontFamily MonoFont { get; } = new("avares://Hikari.Avalonia/Assets/Fonts#Space Mono");

    /// <summary>A file's name with no room for it: cut in the middle, as names that start alike differ at their ends.</summary>
    public static TextTrimming NameTrimming { get; } = TextTrimming.PrefixCharacterEllipsis;

    // Corner radii, largest to smallest. The window and its floating panels carry the largest;
    // anything that sits inside a well steps down so the inner curve stays parallel to the outer.
    public const double PanelRadius = 6;       // the folder and entry panels
    public const double TabRadius = 6;         // active tab top corners, its concave foot, menus
    public const double ControlRadius = 5;     // fields, combo boxes, segmented groups
    public const double ItemRadius = 4;        // rows, menu titles, tabs on hover, buttons
    public const double InnerRadius = 4;       // a button inside a group or a field, menu highlights
    public const double KeyCapRadius = 3;      // key caps, check boxes, scrollbar thumbs
    public const double MarkRadius = 2;        // a square of colour in a row, a thin bar
    public static readonly CornerRadius PanelCorner = new(PanelRadius);
    public static readonly CornerRadius TabCorner = new(TabRadius);
    public static readonly CornerRadius ControlCorner = new(ControlRadius);
    public static readonly CornerRadius ItemCorner = new(ItemRadius);
    public static readonly CornerRadius InnerCorner = new(InnerRadius);
    public static readonly CornerRadius KeyCapCorner = new(KeyCapRadius);
    public static readonly CornerRadius MarkCorner = new(MarkRadius);
    public static readonly Thickness MenuInset = new(MenuPadding);

    public const double WindowTitleHeight = 30;
    public const double MainTitleHeight = 38;  // the explorer's title row, which carries the menus
    public const double MainCaptionWidth = 46;
    public const double MenuHeight = 26;
    public const double MenuItemHeight = 26;   // the list's row rhythm
    public const double MenuSeparatorHeight = 9;
    public const double MenuSectionHeight = 24;
    public const double MenuPadding = 4;       // the frame's inset around its rows
    public const double MenuMinimumWidth = 230;
    public const double MenuWidth = MenuMinimumWidth + 2 * MenuPadding;

    /// <summary>A menu's soft shadow: a wide falloff and a tight contact shade, both cast downwards.</summary>
    public static readonly BoxShadows MenuShadow = BoxShadows.Parse("0 6 16 0 #8C080812, 0 1 4 0 #66080812");

    /// <summary>The transparent room a menu leaves around itself for its shadow; none above, where it meets its title.</summary>
    public static readonly Thickness MenuShadowMargin = new(16, 0, 16, 24);

    /// <summary>A modal card: rounder than a panel, and lifted well clear of the blurred window.</summary>
    public const double SheetRadius = 10;
    public static readonly CornerRadius SheetCorner = new(SheetRadius);
    public const double SheetInnerRadius = SheetRadius - 1;
    // Spread pulled in, so the dense part of the shadow stays under the card and only its soft falloff
    // shows past the rounded corners.
    public static readonly BoxShadows SheetShadow = BoxShadows.Parse("0 16 44 -14 #80080812, 0 2 6 -2 #40080812");
    public const double SheetHeaderHeight = 40;

    /// <summary>A button of a dialog's footer or of Settings, or the one thing an empty page offers.</summary>
    public const double DialogButtonHeight = 28;

    /// <summary>A button in a panel or beside a field, and the field: as tall as a row.</summary>
    public const double ButtonHeight = 26;

    /// <summary>A button inside a row, a field or a heading.</summary>
    public const double SmallButtonHeight = 20;

    /// <summary>A button in a toolbar, a bar of a view or a title strip.</summary>
    public const double BarButtonHeight = 24;

    /// <summary>A dialog's footer, with its buttons: the sheets' and the confirmation and tool dialogs'.</summary>
    public const double DialogFooterHeight = 48;

    /// <summary>A sheet that asks something or takes a few fields.</summary>
    public const double DialogWidth = 440;

    public const double TabStripHeight = 36;
    public const double TabHeight = 32;        // every tab; the active one merges into the toolbar below
    public const double TabWidth = 220;
    public const double NavigationHeight = 46;
    public const double ToolbarControlHeight = 30;
    public const double PanelGutter = 8;
    public const double ListHeaderHeight = 30;
    public const double ListInset = 6;         // rows sit this far inside the panel edge
    public const double StatusHeight = 24;
    public const double ExplorerStatusHeight = 32;
    public const double StatusHintInset = 10;
    public const double SplitHandleHitWidth = 8;
    public const double GridCellWidth = 148;
    public const double GridCellHeight = 112;
    public const double GridCellInset = 3;
    public const double GridContentInset = 10;
    public const double GridGlyphSize = 34;
    public const double RowHeight = 26;

    /// <summary>A row of a tree or a list in a panel beside a view.</summary>
    public const double PanelRowHeight = 24;

    public const double ScrollbarWidth = 12;
    public const double ScrollbarIdleThumbWidth = 4;
    public const double ScrollbarActiveThumbWidth = 8;
    public const double ScrollbarMinThumbLength = 28;
    public const double FontSize = 12;
    public const double SmallFontSize = 10;
    public const double BadgeFontSize = 9;     // the letter or the count in a mark
    public const double NoteFontSize = 11;     // status bars, key hints, what goes with a larger line
    public const double TitleFontSize = 13;    // the menus' titles, the name of a game or a path
    public const double HeadingFontSize = 14;  // what a whole sheet is about

    // Texture dictionary viewer metrics. Its rows are taller only because the
    // thumbnail is the primary recognition aid rather than an entry glyph.
    public const double TextureRailWidth = 340;
    public const double TextureRowHeight = 62;
    public const double TextureThumbnailSize = 50;
    public const double TextureToolbarHeight = 38;

    /// <summary>The controls in the 3D viewer's footer, as the explorer's view switch in a shorter bar.</summary>
    public const double ModelFooterControlHeight = 24;

    /// <summary>The 3D viewer's parts panel's edge, dragged to resize it.</summary>
    public const double PartsEdgeWidth = 5;

    /// <summary>Thickness of a viewport panel tab, matching the overlay toolbar.</summary>
    public const double ViewportTabThickness = 26;

    /// <summary>How far the 3D viewer's axes gizmo sits in from the viewport's top and the Parts tab at its right.</summary>
    public const double GizmoInset = 6;

    /// <summary>How far the 3D viewer's overlay row sits below the viewport's top, centred across it.</summary>
    public const double ToolStripInset = 8;

    public const double TextureMipBarHeight = 32;
    public const double TextureCheckerCellSize = 16;

    // Fixed identity-window metrics. The splash is an expressive surface, but
    // its geometry remains part of the shared design contract.
    public const double SplashWidth = 720;
    public const double SplashHeight = 400;

    /// <summary>Equivalent of QML <c>Qt.rgba</c>: channels in 0..1.</summary>
    public static Color RgbaColor(double r, double g, double b, double a) =>
        Color.FromArgb(Channel(a), Channel(r), Channel(g), Channel(b));

    /// <summary>Equivalent of QML <c>Qt.darker(color, factor)</c> (HSV value divided by factor).</summary>
    public static Color Darker(Color color, double factor = 2.0) => ScaleValue(color, 1.0 / factor);

    /// <summary>Equivalent of QML <c>Qt.lighter(color, factor)</c> (HSV value multiplied by factor).</summary>
    public static Color Lighter(Color color, double factor = 1.5) => ScaleValue(color, factor);

    /// <summary>Equivalent of QML <c>Qt.alpha(color, alpha)</c>.</summary>
    public static Color WithAlpha(Color color, double alpha) => Color.FromArgb(Channel(alpha), color.R, color.G, color.B);

    private static IImmutableSolidColorBrush Hex(string value) => new ImmutableSolidColorBrush(Color.Parse(value));

    private static IImmutableSolidColorBrush Rgba(double r, double g, double b, double a) =>
        new ImmutableSolidColorBrush(RgbaColor(r, g, b, a));

    private static byte Channel(double value) => (byte)Math.Clamp(Math.Round(value * 255.0), 0, 255);

    private static Color ScaleValue(Color color, double factor)
    {
        HsvColor hsv = color.ToHsv();
        double value = Math.Clamp(hsv.V * factor, 0, 1);
        return HsvColor.FromAhsv(hsv.A, hsv.H, hsv.S, value).ToRgb();
    }
}
