using CommonFury;
using FiveFury.Textures;
using HikariHopper.Textures;
using HikariHopper.Games.Gta5.Textures;

namespace HikariHopper.Games.Gta5.Rendering;

/// <summary>GTA V's textures as the viewers draw them: each FiveFury texture's one <see cref="DictionaryTexture"/>.</summary>
internal static class Gta5Textures
{
    /// <summary>The texture drawn for a FiveFury one; null for none, or one FiveFury can't lay out.</summary>
    public static DictionaryTexture? Of(Texture? texture)
    {
        if (texture is null)
            return null;
        try
        {
            return YtdSource.Of(texture);
        }
        catch (ValidationException)
        {
            return null;
        }
    }

    /// <summary>What the viewers can draw of a dictionary's textures.</summary>
    public static IReadOnlyList<DictionaryTexture> Of(TextureDictionary dictionary) =>
        [.. dictionary.Textures.Select(Of).OfType<DictionaryTexture>()];
}
