using System.Collections.Immutable;
using Hikari.Analyzers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace HikariHopper.Tests;

/// <summary>What fails the build where a view leaves the UI library (tools/Hikari.Analyzers), and what it lets through.</summary>
public sealed class ViewAnalyzerTests
{
    private static readonly Lazy<ImmutableArray<MetadataReference>> References = new(() =>
        [.. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(path => Path.GetFileName(path) is var name && (name.StartsWith("System.", StringComparison.Ordinal) || name.StartsWith("Avalonia.", StringComparison.Ordinal) || name.StartsWith("Hikari.Avalonia", StringComparison.Ordinal)))
            .Select(path => MetadataReference.CreateFromFile(path))]);

    [Theory]
    [InlineData("new Button();", "HK001", "ChromeToolButton")]
    [InlineData("new TextBox { Width = 20 };", "HK001", "FlatTextField")]
    [InlineData("new Avalonia.Controls.Primitives.ToggleButton();", "HK001", "Sunken")]
    [InlineData("Color.FromRgb(1, 2, 3);", "HK002", "Color.FromRgb(1, 2, 3)")]
    [InlineData("Color.Parse(\"#102030\");", "HK002", "#102030")]
    [InlineData("new Color(255, 1, 2, 3);", "HK002", "literal colour")]
    [InlineData("Brushes.Red;", "HK002", "Brushes.Red")]
    [InlineData("new FontFamily(\"Arial\");", "HK003", "MonoFont")]
    [InlineData("new TextBlock { FontSize = 12 };", "HK003", "use Hikari.Theme.FontSize")]
    [InlineData("new TextBlock { FontSize = 12.5 };", "HK003", "SmallFontSize (10)")]
    [InlineData("InspectorParts.Line(Hikari.Theme.UiFont, 10, Hikari.Theme.Text);", "HK003", "use Hikari.Theme.SmallFontSize")]
    [InlineData("new CornerRadius(3);", "HK004", "use Hikari.Theme.KeyCapCorner")]
    [InlineData("new CornerRadius(0, 0, 7, 7);", "HK004", "PanelCorner (6)")]
    [InlineData("new ChromeToolButton { Height = 26 };", "HK005", "use Hikari.Theme.ButtonHeight")]
    public async Task What_the_library_has_its_own_of_is_an_error(string made, string rule, string says)
    {
        Diagnostic found = Assert.Single(await Check($"var made = {made}"));

        Assert.Equal((rule, DiagnosticSeverity.Error), (found.Id, found.Severity));
        Assert.Contains(says, found.GetMessage());
    }

    [Theory]
    [InlineData("new ChromeToolButton { Height = Hikari.Theme.ButtonHeight, Width = 30 };")]
    [InlineData("new ChromeToolButton { Height = Hikari.Theme.ToolbarControlHeight - 4 };")]
    [InlineData("new TextBlock { FontSize = Hikari.Theme.SmallFontSize, Height = 17 };")]
    [InlineData("new CornerRadius(0);")]
    [InlineData("new CornerRadius(Hikari.Theme.PanelRadius, Hikari.Theme.PanelRadius, 0, 0);")]
    [InlineData("Brushes.Transparent;")]
    [InlineData("Color.FromRgb(red, 0, 0);")]
    [InlineData("new TextBlock { FontSize = Named };")]
    [InlineData("new TextBox[2];")]
    public async Task What_is_the_themes_or_comes_from_data_passes(string made) => Assert.Empty(await Check($"var made = {made}"));

    [Fact]
    public async Task Sizes_given_several_at_a_time_are_seen()
    {
        ImmutableArray<Diagnostic> found = await Check("var button = new ChromeToolButton(); (button.Width, button.Height) = (22, 22); button.Height = 24;");

        Assert.Equal(["HK005", "HK005"], found.Select(each => each.Id));
    }

    [Fact]
    public async Task A_control_made_from_one_of_Avalonias_is_an_error_and_from_one_of_the_librarys_is_not()
    {
        Assert.Equal("HK001", Assert.Single(await Check("", "class Mine : ListBox { }")).Id);
        Assert.Empty(await Check("", "class Mine : ChromeToolButton { }"));
    }

    [Fact]
    public async Task An_exception_needs_its_reason()
    {
        Assert.Empty(await Check("\n#pragma warning disable HK002 // the system's own pointer\nvar made = Brushes.White;\n#pragma warning restore HK002\n"));
        Assert.Equal("HK000", Assert.Single(await Check("\n#pragma warning disable HK002\nvar made = Brushes.White;\n#pragma warning restore HK002\n")).Id);
        Assert.Empty(await Check("\n#pragma warning disable CS0219\nvar made = 1;\n"));
    }

    [Theory]
    [InlineData("<Button />", "HK001", "ChromeToolButton")]
    [InlineData("<Border Background=\"#102030\" />", "HK002", "#102030")]
    [InlineData("<Border BorderBrush=\"Red\" />", "HK002", "Red")]
    [InlineData("<TextBlock FontSize=\"10\" />", "HK003", "use Hikari.Theme.SmallFontSize")]
    [InlineData("<TextBlock FontFamily=\"Arial\" />", "HK003", "Arial")]
    [InlineData("<Border CornerRadius=\"0,0,6,6\" />", "HK004", "Hikari.Theme.PanelCorner")]
    [InlineData("<h:ChromeToolButton Height=\"20\" />", "HK005", "use Hikari.Theme.SmallButtonHeight")]
    [InlineData("<Style Selector=\"h|ChromeToolButton.small\"><Setter Property=\"Height\" Value=\"21\" /></Style>", "HK005", "21")]
    [InlineData("<Style Selector=\"TextBlock\"><Setter Property=\"TextBlock.FontSize\" Value=\"11\" /></Style>", "HK003", "11")]
    [InlineData("<!-- HK002 --><Border Background=\"{x:Static h:Theme.InsetBg}\" />", "HK000", "why")]
    public async Task Xaml_is_held_to_the_same(string element, string rule, string says)
    {
        Diagnostic found = Assert.Single(await CheckXaml(element));

        Assert.Equal(rule, found.Id);
        Assert.Contains(says, found.GetMessage());
        Assert.Equal(("View.axaml", 1), (found.Location.GetLineSpan().Path, found.Location.GetLineSpan().StartLinePosition.Line));
    }

    [Theory]
    [InlineData("<Border Background=\"{x:Static h:Theme.InsetBg}\" CornerRadius=\"{x:Static h:Theme.PanelCorner}\" Height=\"24\" />")]
    [InlineData("<Border Background=\"Transparent\" CornerRadius=\"0\" />")]
    [InlineData("<TextBlock Text=\"Red\" Name=\"Black\" />")]
    [InlineData("<!-- HK003: the app's own name --><StackPanel><TextBlock FontSize=\"17\" /></StackPanel>")]
    public async Task Xaml_of_the_themes_passes(string element) => Assert.Empty(await CheckXaml(element));

    private static Task<ImmutableArray<Diagnostic>> Check(string body, string types = "") => Run($$"""
        using Avalonia; using Avalonia.Controls; using Avalonia.Media; using Hikari;
        static class View { const double Named = Hikari.Theme.FontSize; static void Build(byte red) { {{body}} } }
        {{types}}
        """, []);

    private static Task<ImmutableArray<Diagnostic>> CheckXaml(string element) =>
        Run("", [new Xaml($"<UserControl xmlns=\"https://github.com/avaloniaui\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" xmlns:h=\"using:Hikari\">\n{element}\n</UserControl>")]);

    private static async Task<ImmutableArray<Diagnostic>> Run(string code, ImmutableArray<AdditionalText> files)
    {
        // Under the app's name, as the library lets it see what isn't public.
        var compilation = CSharpCompilation.Create("HikariHopper", [CSharpSyntaxTree.ParseText(code, path: "View.cs")], References.Value, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Assert.DoesNotContain(compilation.GetDiagnostics(), each => each.Severity == DiagnosticSeverity.Error);
        ImmutableArray<Diagnostic> found = await compilation.WithAnalyzers([new ViewAnalyzer()], new AnalyzerOptions(files)).GetAnalyzerDiagnosticsAsync();
        return [.. found.OrderBy(each => each.Location.SourceSpan.Start)];
    }

    private sealed class Xaml(string text) : AdditionalText
    {
        public override string Path => "View.axaml";

        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text);
    }
}
