#if HIKARI_LIBRARY
namespace Hikari;
#else
namespace HikariHopper.Rendering;
#endif

/// <summary>
/// The theme's colours the 3D views draw with too, as sRGB "#RRGGBB": <c>Hikari.Theme</c> makes its brushes from these. The
/// engine compiles this file as its own, so the views and the window match without either project knowing the other.
/// </summary>
internal static class ThemeColours
{
    public const string WindowBg = "#121322", WindowChrome = "#1B1C2C", ChromeBg = "#2C2D43", Border = "#4D4F6B",
        TextRow = "#C6C8DA", TextFaint = "#9698AF", Accent = "#5E8BD0", InkAsset = "#8FB29B", InkData = "#B88FB6",
        Brass = "#D0A94C", Error = "#DE8481", Ok = "#A8D58A";

    /// <summary>A colour's channels, from "#RRGGBB" (or "#AARRGGBB", its alpha first).</summary>
    public static (byte R, byte G, byte B, byte A) Channels(string hex)
    {
        ReadOnlySpan<char> digits = hex.AsSpan().TrimStart('#');
        uint value = uint.Parse(digits, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture);
        byte alpha = digits.Length == 8 ? (byte)(value >> 24) : (byte)255;
        return ((byte)(value >> 16), (byte)(value >> 8), (byte)value, alpha);
    }
}
