using System.Globalization;
using System.Xml;

namespace HikariHopper.Rendering;

/// <summary>
/// A timecycle's files as GTA V and Red Dead Redemption 2 both write them: a weather's regions, each field at the
/// timecycle's keyframes, and modifiers, each field's two values.
/// </summary>
internal static class TimecycleXml
{
    private static readonly char[] Separators = [' ', '\t', '\r', '\n', ','];

    /// <summary>A weather file's GLOBAL region: each field's values at the keyframes.</summary>
    internal static Dictionary<string, float[]> ParseWeather(string xml) => ParseRegions(xml)[0].Fields;

    /// <summary>
    /// A weather file's regions, in its order, the first being GLOBAL whatever it's called (as the game loads them, by
    /// their place): each field's values at the keyframes.
    /// </summary>
    internal static List<(string Name, Dictionary<string, float[]> Fields)> ParseRegions(string xml)
    {
        var document = new XmlDocument();
        document.LoadXml(xml);
        var regions = new List<(string Name, Dictionary<string, float[]> Fields)>();
        foreach (XmlNode region in document.SelectNodes("//cycle/region")!)
        {
            var fields = new Dictionary<string, float[]>();
            foreach (XmlNode field in region.ChildNodes)
                if (field.NodeType == XmlNodeType.Element)
                    fields[field.Name] = [.. field.InnerText.Split(Separators, StringSplitOptions.RemoveEmptyEntries)
                        .Select(value => float.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture))];
            regions.Add((regions.Count == 0 ? "GLOBAL" : region.Attributes?["name"]?.Value ?? "", fields));
        }
        if (regions.Count == 0)
            throw new InvalidDataException("The weather has no regions.");
        return regions;
    }

    /// <summary>
    /// A modifiers file: each modifier's name, its user flags, and the two values of each field it sets (the second
    /// nought where the file has one only).
    /// </summary>
    internal static IEnumerable<(string Name, uint Flags, Dictionary<string, (float A, float B)> Fields)> ParseModifiers(string xml)
    {
        var document = new XmlDocument();
        document.LoadXml(xml);
        foreach (XmlNode modifier in document.SelectNodes("//modifier[@name]")!)
        {
            var fields = new Dictionary<string, (float, float)>();
            foreach (XmlNode field in modifier.ChildNodes)
                if (field.NodeType == XmlNodeType.Element
                    && field.InnerText.Split(Separators, StringSplitOptions.RemoveEmptyEntries) is [var first, .. var rest]
                    && float.TryParse(first, NumberStyles.Float, CultureInfo.InvariantCulture, out float a))
                    fields[field.Name] = (a, rest is [var second, ..] && float.TryParse(second, NumberStyles.Float, CultureInfo.InvariantCulture, out float b) ? b : 0);
            uint flags = uint.TryParse(modifier.Attributes?["userFlags"]?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint read) ? read : 0;
            yield return (modifier.Attributes!["name"]!.Value, flags, fields);
        }
    }
}
