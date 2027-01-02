using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Hikari.Analyzers;

/// <summary>The rules, and what each says: always what to use instead.</summary>
internal static class Rules
{
    public static readonly DiagnosticDescriptor Reason = new("HK000", "An exception says why", "{0}", "HikariUI", DiagnosticSeverity.Error, true, customTags: WellKnownDiagnosticTags.NotConfigurable);
    public static readonly DiagnosticDescriptor Control = Rule("HK001", "A control of the UI library's");
    public static readonly DiagnosticDescriptor Colour = Rule("HK002", "A colour of the theme's");
    public static readonly DiagnosticDescriptor Font = Rule("HK003", "A font and a size of the theme's");
    public static readonly DiagnosticDescriptor Corner = Rule("HK004", "A corner of the theme's");
    public static readonly DiagnosticDescriptor ButtonHeight = Rule("HK005", "A button height of the theme's");

    public static readonly ImmutableArray<DiagnosticDescriptor> All = ImmutableArray.Create(Reason, Control, Colour, Font, Corner, ButtonHeight);

    private static DiagnosticDescriptor Rule(string id, string title) => new(id, title, "{0}", "HikariUI", DiagnosticSeverity.Error, true,
        "Views are made of the UI library (src/Hikari.Avalonia), as AGENTS.md says. An exception is marked with its reason: '#pragma warning disable " + id + " // why' in C#, '<!-- " + id + ": why -->' before the element in XAML.");

    /// <summary>Avalonia's controls that have one of the library's in their place.</summary>
    public static readonly IReadOnlyDictionary<string, string> Instead = new Dictionary<string, string>
    {
        ["Button"] = "ChromeToolButton",
        ["RepeatButton"] = "ChromeToolButton",
        ["ToggleButton"] = "ChromeToolButton with Sunken",
        ["SplitButton"] = "ChromeToolButton",
        ["DropDownButton"] = "FlatComboBox, or a ChromeToolButton that opens a RetroMenu",
        ["CheckBox"] = "SquareCheckBox, or OnOffSwitch in settings",
        ["ToggleSwitch"] = "OnOffSwitch, or SquareCheckBox in lists and properties",
        ["RadioButton"] = "SegmentedSwitch, or ChoiceWell",
        ["TextBox"] = "FlatTextField, or KeptTextField when it's kept with Enter",
        ["AutoCompleteBox"] = "FlatTextField, or PickerField",
        ["ComboBox"] = "FlatComboBox, or PickerField over a 3D view",
        ["ListBox"] = "PanelList, or ChoiceWell",
        ["NumericUpDown"] = "ScrubField, or WholeNumberField",
        ["Slider"] = "ScrubField with a range",
        ["Menu"] = "RetroMenu",
        ["MenuItem"] = "RetroMenuItem",
        ["ContextMenu"] = "RetroMenu, or MenuRows over a 3D view",
        ["MenuFlyout"] = "RetroMenu, or MenuRows over a 3D view",
        ["Flyout"] = "DropdownWindow",
        ["Expander"] = "InspectorFold",
        ["TabControl"] = "SideRail, or SegmentedSwitch",
        ["TabStrip"] = "SideRail, or SegmentedSwitch",
        ["ProgressBar"] = "ThinProgress",
    };

    public static string NotControl(string name) => $"Avalonia's {name} isn't used in views: use {Instead[name]}";

    public static string NotColour(string colour) => $"{colour} is a literal colour: use one of Hikari.Theme's";

    public static string NotFont(string font) => $"{font} is a literal font: use Hikari.Theme.UiFont, or Hikari.Theme.MonoFont for names, numbers, paths and keys";

    public static string NotSize(double size, ImmutableArray<Token> tokens) => $"{Number(size)} is a literal font size: {Use(size, tokens)}";

    public static string NotCorner(double radius, ImmutableArray<Token> tokens) => $"{Number(radius)} is a literal corner: {Use(radius, tokens)}";

    public static string NotHeight(double height, ImmutableArray<Token> tokens) => $"{Number(height)} is a literal button height: {Use(height, tokens)}";

    // The theme's own of that value, or all there are to choose from.
    private static string Use(double value, ImmutableArray<Token> tokens)
    {
        string[] same = tokens.Where(token => token.Value == value).Select(token => "Hikari.Theme." + token.Name).ToArray();
        return same.Length > 0 ? "use " + string.Join(" or ", same)
            : "use one of Hikari.Theme's: " + string.Join(", ", tokens.OrderBy(token => token.Value).Select(token => $"{token.Name} ({Number(token.Value)})"));
    }

    private static string Number(double value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>A size the theme has: its name and its value.</summary>
internal readonly struct Token(string name, double value)
{
    public string Name { get; } = name;

    public double Value { get; } = value;
}

/// <summary>The theme's sizes, read from the theme the code is built with: what a rule offers is always what there is.</summary>
internal sealed class ThemeTokens
{
    public ThemeTokens(INamedTypeSymbol theme)
    {
        (string Name, double Value)[] sizes = theme.GetMembers().OfType<IFieldSymbol>().Where(field => field is { IsConst: true, ConstantValue: double })
            .Select(field => (field.Name, (double)field.ConstantValue!)).ToArray();
        FontSizes = Of("FontSize", "FontSize");
        Heights = Of("ButtonHeight", "ButtonHeight");
        // A corner is given as its radius is, under the name that's used.
        Corners = Of("Radius", "Corner");

        ImmutableArray<Token> Of(string ending, string called) => sizes.Where(size => size.Name.EndsWith(ending, System.StringComparison.Ordinal))
            .Select(size => new Token(size.Name.Substring(0, size.Name.Length - ending.Length) + called, size.Value))
            .Where(token => theme.GetMembers(token.Name).Length > 0).ToImmutableArray();
    }

    public ImmutableArray<Token> FontSizes { get; }

    public ImmutableArray<Token> Heights { get; }

    public ImmutableArray<Token> Corners { get; }
}
