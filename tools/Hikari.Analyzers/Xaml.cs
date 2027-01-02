using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Hikari.Analyzers;

/// <summary>The rules in XAML: on elements, their attributes, and the setters of styles.</summary>
internal static class Xaml
{
    private const string Avalonia = "https://github.com/avaloniaui";

    private static readonly Regex Hex = new("^#([0-9A-Fa-f]{3,4}|[0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$"), Name = new("^[A-Z][A-Za-z]+$"), Ours = new(@"\bHK\d{3}\b");

    private static readonly string[] Painted = ["Background", "Foreground", "BorderBrush", "Fill", "Stroke", "Color", "Ink", "DimInk", "CaretBrush", "SelectionBrush"];

    public static void Check(string path, SourceText text, ThemeTokens tokens, Action<Diagnostic> report)
    {
        XDocument document;
        try
        {
            document = XDocument.Parse(text.ToString(), LoadOptions.SetLineInfo | LoadOptions.PreserveWhitespace);
        }
        catch (XmlException)
        {
            // Avalonia's own compiler says what's wrong with it.
            return;
        }
        foreach (XComment comment in document.DescendantNodes().OfType<XComment>())
            if (Ours.IsMatch(comment.Value) && !Regex.IsMatch(comment.Value, @"\bHK\d{3}:\s*\w+\s+\w+"))
                Report(Rules.Reason, comment, 4, "An exception to the UI's rules says why: <!-- HK002: why -->");
        foreach (XElement element in document.Descendants())
            Check(element);

        void Check(XElement element)
        {
            string name = element.Name.LocalName;
            if (element.Name.NamespaceName == Avalonia && Rules.Instead.ContainsKey(name))
                Found(Rules.Control, element, element, name.Length, Rules.NotControl(name));
            if (name == "Setter" && element.Attribute("Property")?.Value is { } property && element.Attribute("Value") is { } set)
            {
                string selector = element.Parent?.Attribute("Selector")?.Value ?? element.Parent?.Attribute("TargetType")?.Value ?? "";
                Value(element, set, property.Split('.').Last().Trim(')'), Regex.IsMatch(selector, @"\bChromeToolButton\b"));
                return;
            }
            foreach (XAttribute attribute in element.Attributes().Where(each => !each.IsNamespaceDeclaration))
                Value(element, attribute, attribute.Name.LocalName.Split('.').Last(), name == "ChromeToolButton");
        }

        void Value(XElement element, XAttribute attribute, string property, bool button)
        {
            string value = attribute.Value.Trim();
            if (Hex.IsMatch(value) || Painted.Contains(property) && Name.IsMatch(value) && value != "Transparent")
                Found(Rules.Colour, element, attribute, Length(attribute), Rules.NotColour(value));
            else if (property == "FontFamily" && value.Length > 0 && value[0] != '{')
                Found(Rules.Font, element, attribute, Length(attribute), Rules.NotFont(value));
            else if (property == "FontSize" && Number(value) is { } size)
                Found(Rules.Font, element, attribute, Length(attribute), Rules.NotSize(size, tokens.FontSizes));
            else if (property == "CornerRadius" && value.Split(',', ' ').Select(Number).FirstOrDefault(each => each is not (null or 0)) is { } radius)
                Found(Rules.Corner, element, attribute, Length(attribute), Rules.NotCorner(radius, tokens.Corners));
            else if (property == "Height" && button && Number(value) is { } height)
                Found(Rules.ButtonHeight, element, attribute, Length(attribute), Rules.NotHeight(height, tokens.Heights));
        }

        void Found(DiagnosticDescriptor rule, XElement element, IXmlLineInfo at, int length, string says)
        {
            if (!Excepted(element, rule.Id))
                Report(rule, at, length, says);
        }

        void Report(DiagnosticDescriptor rule, IXmlLineInfo at, int length, string says)
        {
            TextLine line = text.Lines[Math.Max(0, at.LineNumber - 1)];
            int start = Math.Min(line.Start + Math.Max(0, at.LinePosition - 1), line.End);
            var span = new TextSpan(start, Math.Min(length, line.End - start));
            report(Diagnostic.Create(rule, Location.Create(path, span, text.Lines.GetLinePositionSpan(span)), says));
        }
    }

    // A comment before an element excepts it and what's in it.
    private static bool Excepted(XElement element, string rule)
    {
        for (XElement? at = element; at is not null; at = at.Parent)
            for (XNode? before = at.PreviousNode; before is XComment or XText; before = before.PreviousNode)
                if (before is XComment comment && comment.Value.Contains(rule + ":"))
                    return true;
        return false;
    }

    private static int Length(XAttribute attribute) => attribute.ToString().Length;

    private static double? Number(string text) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) ? number : null;
}
