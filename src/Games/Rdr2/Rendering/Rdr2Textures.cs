using System.Runtime.CompilerServices;
using CommonFury.Textures;
using HikariHopper.Textures;
using RedTexture = RedFury.Textures.Texture;
using RedYtd = RedFury.Ytd.Ytd;

namespace HikariHopper.Games.Rdr2.Rendering;

/// <summary>
/// Red Dead Redemption 2's textures as the viewers draw them. Each is made once, so every material drawing it shares one
/// texture, and one upload of it; its pixels are copied out of the resource they were read with, which RedFury's
/// reference whole, so the rest of it isn't kept.
/// </summary>
internal static class Rdr2Textures
{
    private static readonly ConditionalWeakTable<RedTexture, DictionaryTexture?> Converted = [];

    /// <summary>
    /// A texture as the viewer draws it; null for one it doesn't: a cube or volume texture, or one in a format
    /// with no layout it knows. Of an array, as a flame's frames are, the first.
    /// </summary>
    public static DictionaryTexture? Of(RedTexture texture) => Converted.GetValue(texture, static texture =>
    {
        if (texture.Dimension != 1 || texture.Depth < 1)
            return null;
        try
        {
            return new DictionaryTexture(texture.Name, new TextureSurface(texture.Width, texture.Height,
                (TextureFormat)(uint)texture.Format, texture.Mips.Count, KeptPixels.Of(First(texture))));
        }
        catch (NotSupportedException)
        {
            return null;
        }
    });

    // A texture's data; of one with several layers, as a flame's frames are, the first's: each mip holds every layer's.
    private static byte[] First(RedTexture texture)
    {
        if (texture.Depth == 1)
            return texture.Data.ToArray();
        ReadOnlySpan<byte> data = texture.Data.Span;
        var first = new List<byte>();
        foreach (var mip in texture.Mips)
            first.AddRange(data.Slice((int)mip.Offset, (int)(mip.Length / texture.Depth)));
        return [.. first];
    }

    /// <summary>A standalone RDR2 texture dictionary's textures as the viewer reads them: what it can draw of them.</summary>
    public static IReadOnlyList<DictionaryTexture> Dictionary(ReadOnlySpan<byte> data) =>
        [.. RedYtd.Read(data).Textures.Select(Of).OfType<DictionaryTexture>()];
}
