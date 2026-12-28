using System.Globalization;
using System.Numerics;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using CommonFury.Textures;
using HikariHopper.Textures;
using RedFury.Rpf;
using RedFury.World;
using RedTexture = RedFury.Textures.Texture;
using RedTextureFormat = RedFury.Textures.TextureFormat;

namespace HikariHopper.Games.Rdr2.Rendering;

/// <summary>
/// What Red Dead Redemption 2 draws its clouds from (Rdr2/clouds.hlsl): textures/graphics.ytd's noises, its atlas of the
/// clouds' profiles and its cirrus; and what the weather says of them in weather.xml: which of the atlas's columns is its
/// clouds', and its wind.
/// </summary>
/// <param name="Noise">The noise volume's texels, <see cref="NoiseSize"/> each way.</param>
/// <param name="Type">The weather's column of the atlas, nought to one across it.</param>
/// <param name="Wind">The weather's wind in metres a second, its gusts apart.</param>
internal sealed record Rdr2Clouds(byte[] Noise, DictionaryTexture Atlas, DictionaryTexture Swirl, DictionaryTexture Cirrus, DictionaryTexture MapNoise,
    DictionaryTexture? Dither, float Type, Vector2 Wind)
{
    /// <summary>The noise volume's texels each way.</summary>
    internal const int NoiseSize = 32;

    private const int DitherSize = 64;

    internal const string TexturesPath = "platform:/textures/graphics.ytd", WeatherPath = "common:/data/levels/rdr3/weather.xml";

    /// <summary>The clouds of a weather, by its name in weather.xml; null without the textures they're made from.</summary>
    public static Rdr2Clouds? Read(WorldGameSource sources, Rdr2Crypto crypto, string weather)
    {
        if (sources.Find(TexturesPath) is not [.., var dictionary])
            return null;
        byte[]? noise = null;
        DictionaryTexture? atlas = null, swirl = null, cirrus = null, map = null, dither = null;
        foreach (RedTexture texture in dictionary.Load(crypto, entry => RedFury.Ytd.Ytd.FromEntry(entry)).Textures)
            switch (texture.Name.ToLowerInvariant())
            {
                case "cloudnoisevolume" when texture is { Width: NoiseSize, Height: NoiseSize, Depth: NoiseSize, Format: RedTextureFormat.R8Unorm }:
                    noise = texture.Data[..(NoiseSize * NoiseSize * NoiseSize)].ToArray();
                    break;
                case "cloudtypeatlas":
                    atlas = Rdr2Textures.Of(texture);
                    break;
                case "fogsampleoffsetnoise":
                    swirl = Rdr2Textures.Of(texture);
                    break;
                case "clouds_high":
                    cirrus = Rdr2Textures.Of(texture);
                    break;
                case "fog2dnoise512":
                    map = Rdr2Textures.Of(texture);
                    break;
                case "blue_noise_64":
                    dither = Dithering(texture);
                    break;
            }
        if (noise is null || atlas is null || swirl is null || cirrus is null || map is null)
            return null;
        var (type, wind) = sources.Read(WeatherPath) is { } xml ? Weather(Encoding.UTF8.GetString(xml).TrimStart('\uFEFF'), weather) : default;
        return new Rdr2Clouds(noise, atlas, swirl, cirrus, map, dither, type, wind);
    }

    // The game's blue noise, 16 bits a texel, by the higher eight: as fine as a step of the march needs.
    private static DictionaryTexture? Dithering(RedTexture texture)
    {
        if (texture is not { Width: DitherSize, Height: DitherSize, Format: RedTextureFormat.R16Unorm } || texture.Data.Length < DitherSize * DitherSize * 2)
            return null;
        ReadOnlySpan<byte> data = texture.Data.Span;
        var high = new byte[DitherSize * DitherSize];
        for (int i = 0; i < high.Length; i++)
            high[i] = data[i * 2 + 1];
        return new DictionaryTexture(texture.Name, new TextureSurface(DitherSize, DitherSize, TextureFormat.R8Unorm, 1, high));
    }

    /// <summary>
    /// A weather's clouds in weather.xml: its CloudType, and its wind, midway between its least and most, blowing towards
    /// its WindAngle (degrees from north, anticlockwise as the game's headings); nought for what the file hasn't.
    /// </summary>
    internal static (float Type, Vector2 Wind) Weather(string xml, string name)
    {
        XElement? weather;
        try
        {
            weather = XDocument.Parse(xml).Descendants("Item").FirstOrDefault(item => item.Element("CloudType") is not null
                && string.Equals(item.Element("Name")?.Value.Trim(), name, StringComparison.OrdinalIgnoreCase));
        }
        catch (XmlException)
        {
            return default;
        }
        float Value(string field) => float.TryParse(weather?.Element(field)?.Attribute("value")?.Value, NumberStyles.Float, CultureInfo.InvariantCulture,
            out float value) ? value : 0;
        float angle = Value("WindAngle") * MathF.PI / 180;
        return (Value("CloudType"), new Vector2(-MathF.Sin(angle), MathF.Cos(angle)) * ((Value("WindMin") + Value("WindMax")) / 2));
    }
}
