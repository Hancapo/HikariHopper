using System.Globalization;

namespace HikariHopper.Core;

/// <summary>
/// A game's visualsettings.dat (GTA V's and Red Dead Redemption 2's share the format): each setting's name and its
/// values, one setting a line, <c>#</c> starting a comment. The game reads a setting with the default its code gives,
/// which counts only where the file hasn't it.
/// </summary>
internal sealed class VisualSettings
{
    private readonly Dictionary<string, float[]> settings;

    private VisualSettings(Dictionary<string, float[]> settings) => this.settings = settings;

    /// <summary>A visualsettings.dat's settings: each line's name and the numbers after it, up to a comment.</summary>
    internal static VisualSettings Parse(string text)
    {
        var settings = new Dictionary<string, float[]>(StringComparer.OrdinalIgnoreCase);
        foreach (string raw in text.Split('\n'))
        {
            string line = raw;
            int comment = line.IndexOf('#');
            if (comment >= 0)
                line = line[..comment];
            string[] parts = line.Split((char[])[' ', '\t', '\r'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
                continue;
            var values = new List<float>();
            foreach (string part in parts.Skip(1))
            {
                if (!float.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out float value))
                    break;
                values.Add(value);
            }
            if (values.Count > 0)
                settings[parts[0]] = [.. values];
        }
        return new VisualSettings(settings);
    }

    /// <summary>A setting's first value, or the game's default for it where the file hasn't it.</summary>
    public float Get(string name, float fallback) => settings.TryGetValue(name, out float[]? values) ? values[0] : fallback;
}
